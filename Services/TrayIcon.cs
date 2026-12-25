using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>托盘右键菜单里的一项。</summary>
public sealed class TrayMenuItem
{
    public string Text { get; set; } = "";

    /// <summary>
    /// 文字前的图标（Segoe MDL2 字形码，如 <c>"\uE721"</c>）。空串 = 这一项不画图标。
    /// ⚠️ 只用 E7 / E8 / E9 段，Win10 才不缺字形（同 AGENTS §1.3 第 4 条）。
    /// </summary>
    public string Glyph { get; set; } = "";

    /// <summary>点中后通过 <see cref="TrayIcon.CommandInvoked"/> 发出来的命令名。</summary>
    public string Command { get; set; } = "";

    /// <summary>true 就是一条分隔线（忽略 Text/Command）。</summary>
    public bool Separator { get; set; }

    /// <summary>双击托盘图标时默认执行的那项（生成本默认项，画粗体）。</summary>
    public bool IsDefault { get; set; }
}

/// <summary>
/// 系统托盘图标（自己 P/Invoke Shell_NotifyIcon，不引第三方包）。
/// 做法：建一个不可见的普通顶层窗口当"消息窗口"，托盘消息都发到它；
/// 左键单击 → <see cref="LeftClick"/>；右键 → 弹原生菜单 → <see cref="CommandInvoked"/>。
/// 用法：new TrayIcon(path) → Setup(tip) → 事件挂上；不用了 Dispose。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    // ── Win32 常量 ─────────────────────────────────────────────
    private const uint WM_APP = 0x8000;
    private const uint WM_TRAY = WM_APP + 1;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_NULL = 0x0000;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_DEVICECHANGE = 0x0219;

    private const uint DBT_DEVICEARRIVAL = 0x8000;
    private const uint DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const uint DBT_DEVTYP_VOLUME = 0x0002;
    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10;
    private const uint NIIF_INFO = 0x1;
    private const uint NIN_BALLOONUSERCLICK = 0x0405;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x0010, LR_DEFAULTSIZE = 0x0040;
    private const uint TPM_RETURNCMD = 0x0100, TPM_NONOTIFY = 0x0080;
    private const uint MF_STRING = 0x0000, MF_SEPARATOR = 0x0800, MF_DEFAULT = 0x1000;

    private static readonly IntPtr HWND_TOP = IntPtr.Zero;

    /// <summary>左键单击托盘图标（一般用来显示/隐藏主窗口）。</summary>
    public event Action? LeftClick;

    /// <summary>右键菜单选中某项，参数是菜单 id（show / palette / update / exit）。</summary>
    public event Action<string>? CommandInvoked;

    /// <summary>用户点了气泡通知（系统通知）本体。</summary>
    public event Action? BalloonClicked;

    /// <summary>
    /// 卷到达 / 移除（U 盘、移动硬盘等）。参数：是否到达、盘符字母（如 <c>["E"]</c>）。
    /// 回调发生在消息窗口的线程（建窗口时的 UI 线程）。
    /// </summary>
    public event Action<bool, string[]>? VolumeChanged;

    /// <summary>
    /// 右键菜单的呈现方式。参数 = 菜单项、选中某项后的回调；返回 true 表示已经弹出来了。
    /// 没订阅、或订阅方返回 false / 抛异常时，退回 <see cref="ShowNativeMenu"/> 的 Win32 原生菜单。
    /// </summary>
    public Func<IReadOnlyList<TrayMenuItem>, Action<string>, bool>? MenuRequested;

    /// <summary>
    /// 右键菜单内容（按顺序显示）。留空就用默认那几项。
    /// 可以挂多个托盘图标实例，各自给自己的菜单。
    /// </summary>
    public List<TrayMenuItem> MenuItems { get; } = new();

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_VOLUME
    {
        public uint dbcv_size;
        public uint dbcv_devicetype;
        public uint dbcv_reserved;
        public uint dbcv_unitmask;
        public ushort dbcv_flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, string lpszName, uint uType, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved,
        IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, UIntPtr nIDEvent);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegisterDeviceNotificationW")]
    private static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, ref DEV_BROADCAST_VOLUME notificationFilter, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    // 托盘自动重试：开机自启时 explorer 可能还没就绪，第一次 NIM_ADD 会失败。
    // 原实现失败后整场会话都不会再挂图标，用户就只剩任务管理器一个入口（2026-11-27 加）。
    private const uint RetryTimerId = 1;
    private const uint RetryIntervalMs = 1000;
    private const int MaxRetries = 15;
    private int _retryCount;

    // ── 实例状态 ───────────────────────────────────────────────
    private readonly string _className = "CshTrayIconWnd_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _iconPath;
    private readonly WndProcDelegate _proc;          // 必须留引用，否则委托被 GC 后回调直接崩
    private readonly uint _taskbarCreated;
    private IntPtr _hwnd = IntPtr.Zero;
    private IntPtr _hIcon = IntPtr.Zero;
    private string _tip = "ClassSoftwareHub";
    private bool _added;
    private bool _disposed;
    private IntPtr _deviceNotify = IntPtr.Zero;

    public bool IsReady => _added;

    public TrayIcon(string iconPath)
    {
        _iconPath = iconPath;
        _proc = WndProc;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    }

    private static void Log(string message)
    {
        try
        {
            Core.AppLog.Info("tray", message);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TrayIcon", "Services/TrayIcon.cs:214", __ex); }
    }

    /// <summary>建窗口 + 把图标挂上托盘。失败返回 false（不会抛）。</summary>
    public bool Setup(string tip)
    {
        _tip = tip;
        try
        {
            var hInstance = GetModuleHandle(null);
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = hInstance,
                lpszClassName = _className,
            };
            if (RegisterClassEx(ref wc) == 0)
                Log($"RegisterClassEx 失败: {Marshal.GetLastWin32Error()}");

            // 不可见的顶层窗口（不能用 message-only：那类窗口收不到 TaskbarCreated 广播）
            _hwnd = CreateWindowEx(0, _className, "ClassSoftwareHub tray", 0,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                Log($"CreateWindowEx 失败: {Marshal.GetLastWin32Error()}");
                return false;
            }

            RegisterVolumeNotification();

            var ok = AddIcon();
            if (!ok) BeginRetry();
            return ok;
        }
        catch (Exception ex)
        {
            Log("Setup 异常: " + ex);
            return false;
        }
    }

    /// <summary>
    /// 在托盘消息窗口上登记卷到达 / 移除通知（U 盘插拔提示用）。
    /// 失败不影响托盘本身，只记日志。
    /// </summary>
    private void RegisterVolumeNotification()
    {
        try
        {
            if (_hwnd == IntPtr.Zero || _deviceNotify != IntPtr.Zero) return;

            var filter = new DEV_BROADCAST_VOLUME
            {
                dbcv_size = (uint)Marshal.SizeOf<DEV_BROADCAST_VOLUME>(),
                dbcv_devicetype = DBT_DEVTYP_VOLUME,
            };
            _deviceNotify = RegisterDeviceNotification(_hwnd, ref filter, DEVICE_NOTIFY_WINDOW_HANDLE);
            if (_deviceNotify == IntPtr.Zero)
                Log($"登记卷插拔通知失败: {Marshal.GetLastWin32Error()}");
        }
        catch (Exception ex)
        {
            Log("登记卷插拔通知异常: " + ex.Message);
        }
    }

    /// <summary>首次挂载失败后每秒重试一次（最多 <see cref="MaxRetries"/> 次，共约 15 秒）。</summary>
    private void BeginRetry()
    {
        try
        {
            if (_disposed || _hwnd == IntPtr.Zero) return;

            _retryCount = 0;
            if (SetTimer(_hwnd, (UIntPtr)RetryTimerId, RetryIntervalMs, IntPtr.Zero) == UIntPtr.Zero)
            {
                Log("托盘重试定时器启动失败");
                return;
            }

            Log($"托盘暂不可用，已启动自动重试（每 {RetryIntervalMs}ms 一次，最多 {MaxRetries} 次）");
        }
        catch (Exception ex)
        {
            Log("启动托盘重试失败: " + ex.Message);
        }
    }

    private void StopRetry()
    {
        try
        {
            if (_hwnd != IntPtr.Zero) KillTimer(_hwnd, (UIntPtr)RetryTimerId);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TrayIcon", "Services/TrayIcon.cs:282", __ex); }
    }

    private bool AddIcon()
    {
        try
        {
            if (_hIcon == IntPtr.Zero && File.Exists(_iconPath))
                _hIcon = LoadImage(IntPtr.Zero, _iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);

            var data = new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAY,
                hIcon = _hIcon,
                szTip = _tip,
                szInfo = "",
                szInfoTitle = "",
            };

            _added = Shell_NotifyIcon(NIM_ADD, ref data);
            if (!_added)
                Log($"Shell_NotifyIcon(NIM_ADD) 失败: {Marshal.GetLastWin32Error()} cbSize={data.cbSize} hwnd={_hwnd} icon={_hIcon}");
            else
                Log($"托盘图标已挂上（hwnd={_hwnd}，icon={_hIcon}，cbSize={data.cbSize}）");
            return _added;
        }
        catch (Exception ex)
        {
            Log("AddIcon 异常: " + ex);
            return false;
        }
    }

    /// <summary>改提示文字（鼠标悬停显示）。</summary>
    public void SetTip(string tip)
    {
        _tip = tip;
        if (!_added) return;
        try
        {
            var data = new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = NIF_TIP,
                szTip = tip,
                szInfo = "",
                szInfoTitle = "",
            };
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TrayIcon", "Services/TrayIcon.cs:338", __ex); }
    }

    /// <summary>
    /// 弹一条系统通知（托盘气泡）。主窗口没露脸的时候用它提醒"有新版本"。
    /// 用户点通知 → <see cref="BalloonClicked"/>。
    /// </summary>
    public void ShowBalloon(string title, string text)
    {
        if (!_added) return;
        try
        {
            var data = new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = NIF_INFO | NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAY,
                hIcon = _hIcon,
                szTip = _tip,
                szInfo = Clip(text, 255),
                szInfoTitle = Clip(title, 63),
                dwInfoFlags = NIIF_INFO,
                uVersion = 4,
            };
            var ok = Shell_NotifyIcon(NIM_MODIFY, ref data);
            if (!ok) Log($"ShowBalloon 失败: {Marshal.GetLastWin32Error()}");
        }
        catch (Exception ex)
        {
            Log("ShowBalloon 异常: " + ex.Message);
        }
    }

    private static string Clip(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max]);

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_TRAY)
            {
                var evt = (uint)(lParam.ToInt64() & 0xFFFF);
                if (evt == WM_LBUTTONUP)
                {
                    LeftClick?.Invoke();
                    return IntPtr.Zero;
                }
                if (evt == WM_RBUTTONUP)
                {
                    ShowMenu();
                    return IntPtr.Zero;
                }
                if (evt == NIN_BALLOONUSERCLICK)
                {
                    BalloonClicked?.Invoke();
                    return IntPtr.Zero;
                }
            }
            else if (msg == WM_DEVICECHANGE)
            {
                var evt = (uint)wParam.ToInt64();
                if ((evt == DBT_DEVICEARRIVAL || evt == DBT_DEVICEREMOVECOMPLETE) && lParam != IntPtr.Zero)
                {
                    var volume = Marshal.PtrToStructure<DEV_BROADCAST_VOLUME>(lParam);
                    if (volume.dbcv_devicetype == DBT_DEVTYP_VOLUME)
                    {
                        var letters = new List<string>();
                        for (var i = 0; i < 26; i++)
                        {
                            if ((volume.dbcv_unitmask & (1u << i)) != 0)
                                letters.Add(((char)('A' + i)).ToString());
                        }

                        if (letters.Count > 0)
                            VolumeChanged?.Invoke(evt == DBT_DEVICEARRIVAL, letters.ToArray());
                    }
                }
                return IntPtr.Zero;
            }
            else if (msg == WM_DESTROY)
            {
                _added = false;
            }
            else if (msg == WM_TIMER && (uint)wParam.ToInt64() == RetryTimerId)
            {
                // 开机自启时 explorer 还没起好，第一次 NIM_ADD 会失败；这里逐秒补挂
                if (_added || _disposed)
                {
                    StopRetry();
                }
                else if (++_retryCount > MaxRetries)
                {
                    StopRetry();
                    Log($"托盘重试 {MaxRetries} 次仍未成功，本次会话不再尝试");
                }
                else if (AddIcon())
                {
                    StopRetry();
                    Log($"托盘图标在第 {_retryCount} 次重试后挂上");
                }

                return IntPtr.Zero;
            }
            else if (_taskbarCreated != 0 && msg == _taskbarCreated)
            {
                // 资源管理器重启 → 图标丢了，重新挂上
                _added = false;
                if (!AddIcon()) BeginRetry();
            }
        }
        catch (Exception ex)
        {
            Log("WndProc 异常: " + ex);
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// 右键：先问宿主能不能用 WinUI 菜单画（路线图第 25 项），画不了再退回原生 Win32 菜单。
    /// </summary>
    private void ShowMenu()
    {
        var items = MenuItems.Count > 0 ? MenuItems : DefaultMenu();

        if (MenuRequested is { } present)
        {
            try
            {
                if (present(items, cmd => CommandInvoked?.Invoke(cmd)))
                    return;
            }
            catch (Exception ex)
            {
                Log("WinUI 菜单失败，退回原生菜单: " + ex);
            }
        }

        ShowNativeMenu(items);
    }

    /// <summary>Win32 原生右键菜单（回退路径；没有 UI 框架参与，永远都能弹）。</summary>
    private void ShowNativeMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            var live = new List<TrayMenuItem>();
            uint nextId = 1;
            foreach (var item in items)
            {
                if (item.Separator)
                {
                    AppendMenu(menu, MF_SEPARATOR, 0, null);
                    continue;
                }

                var id = nextId++;
                live.Add(item);
                AppendMenu(menu, MF_STRING | (item.IsDefault ? MF_DEFAULT : 0), new IntPtr(id), item.Text);
            }

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);   // 不设前台，菜单点外面不会消失
            var cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_NONOTIFY, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (cmd > 0 && cmd <= live.Count)
                CommandInvoked?.Invoke(live[cmd - 1].Command);
        }
        catch (Exception ex)
        {
            Log("ShowMenu 异常: " + ex);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static List<TrayMenuItem> DefaultMenu() => new()
    {
        new TrayMenuItem { Text = "打开主界面", Command = "show", Glyph = "\uE80F", IsDefault = true },
        new TrayMenuItem { Text = "常用工具", Command = "palette", Glyph = "\uE71D" },
        new TrayMenuItem { Separator = true },

        // 2026-11-29 起把侧边栏里最常用的几件直接搬到托盘：讲台上不必先开主界面再点。
        new TrayMenuItem { Text = "Markdown 写作", Command = "tool-markdown", Glyph = "\uE70F" },
        new TrayMenuItem { Text = "文件快搜", Command = "file-search", Glyph = "\uE721" },
        new TrayMenuItem { Text = "截屏贴图", Command = "screenshot", Glyph = "\uE722" },
        new TrayMenuItem { Text = "自由视角", Command = "free-view", Glyph = "\uE890" },
        new TrayMenuItem { Text = "放大镜", Command = "mag", Glyph = "\uE8A3" },
        new TrayMenuItem { Separator = true },

        new TrayMenuItem { Text = "检查更新", Command = "update", Glyph = "\uE895" },
        new TrayMenuItem { Separator = true },
        new TrayMenuItem { Text = "退出", Command = "exit", Glyph = "\uE7E8" },
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            StopRetry();
            if (_added)
            {
                var data = new NOTIFYICONDATA
                {
                    cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                    hWnd = _hwnd,
                    uID = 1,
                    szTip = "",
                    szInfo = "",
                    szInfoTitle = "",
                };
                Shell_NotifyIcon(NIM_DELETE, ref data);
                _added = false;
            }
            if (_deviceNotify != IntPtr.Zero)
            {
                UnregisterDeviceNotification(_deviceNotify);
                _deviceNotify = IntPtr.Zero;
            }
            if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
            UnregisterClass(_className, GetModuleHandle(null));
            if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TrayIcon", "Services/TrayIcon.cs:545", __ex); }
        _hwnd = IntPtr.Zero;
        _hIcon = IntPtr.Zero;
    }
}
