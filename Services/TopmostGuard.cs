using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 置顶守卫：别让 Windows 把置顶窗口挤下去（2026-12-06）。
///
/// <para>
/// 背景：<c>OverlappedPresenter.IsAlwaysOnTop</c> 只在设置那一刻写一次 <c>WS_EX_TOPMOST</c>。
/// 之后别的程序把自己也设成置顶、全屏程序抢顶层、shell 重启，都可能让本窗口退回普通层级 ——
/// 而 <c>WS_EX_TOPMOST</c> 位还在，窗口自己不会知道，用户看到的就是"设了置顶却被挡住了"。
/// </para>
///
/// <para>
/// 解决方式参考 ClassIsland：监听系统事件，发现层级被改就重新 <c>SetWindowPos(HWND_TOPMOST)</c>。
/// ⛔ <b>刻意不用 UIAccess</b>：那要代码签名证书 + 装进 Program Files + UAC 提权，
/// 才能盖住任务管理器与安全桌面；日常"被别的窗口挡住"用不上它，代价与收益不成比例。
/// </para>
///
/// <para>
/// 四档（<see cref="TopmostGuardModes"/>）：
/// 关 / 窗口层级变化时（默认）/ 前台窗口变化时 / 每 1000ms。
/// 前两档走 <c>SetWinEventHook</c>，第三档走调度器定时器。
/// </para>
///
/// <para>
/// ⚠️ 所有重设都带 <c>SWP_NOACTIVATE</c>，绝不抢焦点；窗口已最小化或不可见时跳过，
/// 免把最小化的窗口硬拽回桌面。
/// </para>
/// </summary>
public static class TopmostGuard
{
    private const int HwndTopmost = -1;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectReorder = 0x8014;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private delegate void WinEventDelegate(
        IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate pfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    /// <summary>受守卫的窗口句柄。窗口关闭时要 <see cref="Untrack"/>，否则会往已销毁的句柄发消息。</summary>
    private static readonly HashSet<IntPtr> Tracked = new();

    private static string _mode = TopmostGuardModes.Off;
    private static IntPtr _hookZOrder;
    private static IntPtr _hookForeground;
    private static DispatcherQueueTimer? _timer;

    /// <summary>后两档的重复触发节流：同一批事件里只重设一次，最少隔 150ms。</summary>
    private static long _lastReassertTicks;

    // 委托必须由静态字段托住，否则 GC 回收后回调地址失效（Win32 回调最常见的坑）。
    private static readonly WinEventDelegate ZOrderProc = OnZOrderEvent;
    private static readonly WinEventDelegate ForegroundProc = OnForegroundEvent;

    /// <summary>当前档位，取值见 <see cref="TopmostGuardModes"/>。</summary>
    public static string Mode => _mode;

    /// <summary>
    /// 按设置应用档位。设置里改档、启动时恢复，都走这里。
    /// </summary>
    public static void Apply(string? mode)
    {
        var next = TopmostGuardModes.Normalize(mode);
        if (next == _mode && (_hookZOrder != IntPtr.Zero || _hookForeground != IntPtr.Zero || _timer is not null))
            return;

        Stop();

        _mode = next;

        switch (next)
        {
            case TopmostGuardModes.ZOrder:
                _hookZOrder = SetWinEventHook(
                    EventObjectReorder, EventObjectReorder, IntPtr.Zero, ZOrderProc,
                    0, 0, WineventOutOfContext | WineventSkipOwnProcess);
                break;

            case TopmostGuardModes.Foreground:
                _hookForeground = SetWinEventHook(
                    EventSystemForeground, EventSystemForeground, IntPtr.Zero, ForegroundProc,
                    0, 0, WineventOutOfContext | WineventSkipOwnProcess);
                break;

            case TopmostGuardModes.Timer:
                var queue = DispatcherQueue.GetForCurrentThread();
                if (queue is null) return;

                _timer = queue.CreateTimer();
                _timer.Interval = TimeSpan.FromMilliseconds(1000);
                _timer.IsRepeating = true;
                _timer.Tick += (_, _) => ReassertAll();
                _timer.Start();
                break;
        }
    }

    /// <summary>登记一个应当保持置顶的窗口。</summary>
    public static void Track(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        Tracked.Add(hwnd);
        Reassert(hwnd);
    }

    /// <summary>窗口关闭时摘掉登记。</summary>
    public static void Untrack(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        Tracked.Remove(hwnd);
    }

    public static void Untrack(Microsoft.UI.Xaml.Window window)
    {
        try { Untrack(WinRT.Interop.WindowNative.GetWindowHandle(window)); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TopmostGuard", "Services/TopmostGuard.cs:147", __ex); }
    }

    /// <summary>
    /// 立即把窗口重新设回置顶。调用方主动设过置顶后也可以调一次。
    ///
    /// <para>
    /// 不检查 <c>WS_EX_TOPMOST</c> 位是否还在 —— 登记在 <see cref="Tracked"/> 里的窗口，
    /// 语义就是「它应当置顶」。样式被别的程序摘掉时恰好是这个方法要救的情况。
    /// 反过来说：用户关掉置顶时必须 <see cref="Untrack"/>，否则会被这里硬塞回去。
    /// </para>
    /// </summary>
    public static void Reassert(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return;

        _ = SetWindowPos(hwnd, new IntPtr(HwndTopmost), 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>停止监听并清空登记（退出程序时调）。</summary>
    public static void Stop()
    {
        if (_hookZOrder != IntPtr.Zero)
        {
            UnhookWinEvent(_hookZOrder);
            _hookZOrder = IntPtr.Zero;
        }

        if (_hookForeground != IntPtr.Zero)
        {
            UnhookWinEvent(_hookForeground);
            _hookForeground = IntPtr.Zero;
        }

        if (_timer is not null)
        {
            try { _timer.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TopmostGuard", "Services/TopmostGuard.cs:185", __ex); }
            _timer = null;
        }
    }

    private static void ReassertAll()
    {
        // 定时档每秒一次，不节流；事件档两个回调共用同一个节流窗口。
        foreach (var hwnd in Tracked) Reassert(hwnd);
    }

    private static void OnZOrderEvent(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        // EVENT_OBJECT_REORDER 会因任何窗口加删而疯狂触发，节流后只保留首帧。
        if (TooSoon()) return;
        ReassertAll();
    }

    private static void OnForegroundEvent(IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (TooSoon()) return;
        ReassertAll();
    }

    private static bool TooSoon()
    {
        var now = Environment.TickCount64;
        if (now - _lastReassertTicks < 250) return true;
        _lastReassertTicks = now;
        return false;
    }
}

/// <summary>置顶守卫的四档（2026-12-06）。存字符串不存枚举序号 —— 序号一变老配置就错位。</summary>
public static class TopmostGuardModes
{
    public const string Off = "off";
    public const string ZOrder = "zorder";
    public const string Foreground = "foreground";
    public const string Timer = "timer";

    public static string Normalize(string? value) => value switch
    {
        ZOrder => ZOrder,
        Foreground => Foreground,
        Timer => Timer,
        _ => Off,
    };
}
