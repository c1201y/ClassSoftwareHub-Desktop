using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 秒表的**全局**状态与标记记录（2026-12-27 与 <see cref="ClassroomTimer"/> 对齐）。
///
/// <para>
/// 为什么要有这一层：悬浮窗和主界面的「课堂计时器 → 秒表」必须共用同一块表，
/// 中途点「返回应用界面」或打开工具窗口时不能断表，标记记录也要跟着走。
/// 时间基准用单调 <see cref="Stopwatch"/>，不受系统时间变更影响。
/// </para>
///
/// <para>
/// ⛔ 不持有任何页面 / 控件引用；界面在 Loaded 订阅 <see cref="Tick"/>、Unloaded 退订。
/// </para>
/// </summary>
public static class ClassroomStopwatch
{
    private static readonly object Gate = new();

    private static DispatcherQueueTimer? _tick;
    private static readonly Stopwatch Clock = new();
    private static long _baseMs;
    private static bool _running;

    /// <summary>每一帧刷新（33ms）。</summary>
    public static event Action? Tick;

    /// <summary>标记记录（有序，跨页面共用；界面直接绑定这个集合）。</summary>
    public static ObservableCollection<string> Marks { get; } = new();

    public static bool Running
    {
        get { lock (Gate) return _running; }
    }

    public static long ElapsedMs()
    {
        lock (Gate) return _baseMs + (_running ? Clock.ElapsedMilliseconds : 0);
    }

    public static void Start()
    {
        lock (Gate)
        {
            if (_running) return;
            _running = true;
            Clock.Restart();
        }
        EnsurePump();
        _tick?.Start();
    }

    public static void Pause()
    {
        lock (Gate)
        {
            if (!_running) return;
            _baseMs += Clock.ElapsedMilliseconds;
            _running = false;
            Clock.Reset();
        }
        _tick?.Stop();
        NotifyTick();
    }

    public static void Reset()
    {
        lock (Gate)
        {
            _running = false;
            _baseMs = 0;
            Clock.Reset();
        }
        _tick?.Stop();
        Marks.Clear();
        NotifyTick();
    }

    /// <summary>记下当前时刻；格式与倒计时毫秒显示一致（百分秒）。</summary>
    public static void AddMark()
    {
        var ms = ElapsedMs();
        Marks.Add($"{Marks.Count + 1}. {Format(ms)}");
    }

    public static string Format(long ms)
    {
        var safe = Math.Max(0, ms);
        var hours = safe / 3_600_000;
        var minutes = safe % 3_600_000 / 60_000;
        var seconds = safe % 60_000 / 1000;
        var hundredths = safe % 1000 / 10;
        var head = hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes:00}:{seconds:00}";
        return $"{head}.{hundredths:00}";
    }

    private static void EnsurePump()
    {
        if (_tick is not null) return;

        var queue = App.MainWindow?.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        if (queue is null) return;

        _tick = queue.CreateTimer();
        _tick.Interval = TimeSpan.FromMilliseconds(33);
        _tick.IsRepeating = true;
        _tick.Tick += (_, _) => NotifyTick();
    }

    private static void NotifyTick()
    {
        try { Tick?.Invoke(); }
        catch (Exception ex) { Core.AppLog.Info("stopwatch", "刷新秒表失败：" + ex.Message); }
    }
}
