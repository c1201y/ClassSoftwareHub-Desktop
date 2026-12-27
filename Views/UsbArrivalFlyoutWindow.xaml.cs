using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Usb;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>浮窗里「最近文档」的一行。</summary>
public sealed class UsbFlyoutFileRow
{
    public required UsbRecentFile File { get; init; }

    public string Name => File.Name;
    public string FullPath => File.FullPath;
    public string SizeText => File.SizeText;

    public string Detail
    {
        get
        {
            var folder = string.IsNullOrEmpty(File.Folder) ? "根目录" : File.Folder;
            return $"{File.Category}　·　{folder}　·　{File.ActivityTime:MM-dd HH:mm}";
        }
    }
}

/// <summary>
/// U 盘浮窗（2026-12-25 三改）：
///
/// <para>
/// 多设备：每台 U 盘各自一个窗口（用物理设备 InstanceId 区分），气泡沿同一条边错开停靠，
/// 展开时互斥（同时只展开一张卡片），任何一次收起 / 失焦都一起收成气泡。
/// </para>
/// <para>
/// 形态与动画：窗口尺寸恒等于卡片尺寸，收起时用 <c>SetWindowRgn</c> 把窗口裁成贴边气泡形状；
/// 展开 / 收起只逐帧改窗口区域形状（窗口尺寸与内容布局不变，避免逐帧重排造成的错位与亚克力黑块），
/// 同时把 U 盘图标从气泡中心飞到卡片左上角（收起时反向飞回）。
/// </para>
/// <para>
/// 失焦收起：展开后一旦前台不再是本应用的 U 盘窗口（或未激活状态下鼠标点到卡片外）即自动收起，
/// 不会以展开态长期压在别的窗口下面。
/// </para>
/// </summary>
public sealed partial class UsbArrivalFlyoutWindow : Window
{
    private const int PanelWidthDip = 420;
    private const int MarginDip = 20;
    private const int MinHeightDip = 120;
    private const double ExpandMs = 320;
    private const double CollapseMs = 240;
    private const double ResizeMs = 280;
    private const double SnapMs = 220;
    private const int SuccessCollapseMs = 2600;
    private const int CollapsedRows = 10;
    private const double ListMaxHeightDip = 570;
    private const int DragThresholdDip = 6;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int RgnOr = 2;

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNotTopmost = new(-2);
    private static readonly IntPtr HwndTop = IntPtr.Zero;

    /// <summary>所有设备的浮窗（每台 U 盘一个）。</summary>
    private static readonly List<UsbArrivalFlyoutWindow> _windows = new();

    private readonly FlyoutChrome _chrome;
    private readonly DispatcherQueueTimer _collapseTimer;
    private readonly DispatcherQueueTimer _focusTimer;

    private string _deviceKey = "";
    private UsbDevice? _device;
    private List<UsbRecentFile> _files = new();
    private List<UsbFlyoutFileRow> _rows = new();
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private UsbRecentMonitor? _recentMonitor;
    private bool _recentEnabled;
    private bool _recentDirty;
    private bool _loading;
    private bool _loaded;
    private bool _showAll;
    private bool _ejectInProgress;
    private int _deviceEpoch;

    private bool _visible;
    private bool _collapsed = true;
    private bool _animating;
    private bool _dirtyLayout;
    private RectInt32 _currentRect;      // 窗口矩形（= 卡片矩形，收起时也保持卡片大小，靠区域裁剪）
    private RectInt32 _bubbleRect;       // 气泡在屏幕上的矩形

    // 气泡停靠位置（持久化到设置）
    private string _bubbleEdge = "right";
    private double _bubbleRatio = double.NaN;

    // 气泡拖动（照侧边栏折叠条的普通 Grid + 指针事件；拖动时整体平移大窗口、区域不动）
    private bool _pressingBubble;
    private bool _draggingBubble;
    private PointInt32 _pressCursor;
    private RectInt32 _pressBubbleRect;
    private PointInt32 _localOffsetAtPress;

    // 失焦自动收起：轮询前台窗口
    private IntPtr _foregroundAtExpand;
    private bool _hadFocus;

    // 文件打开：等目标程序窗口真正出现后，把它抬到前台并收起卡片
    private int _openEpoch;
    private bool _opening;

    private int _slideEpoch;
    private EventHandler<object>? _slideFrame;
    private DispatcherQueueTimer? _slideWatchdog;

    // ── 对外入口 ──────────────────────────────────────────────────────────

    /// <summary>设置里的气泡尺寸（dip）：小 40 / 标准 52 / 大 64。</summary>
    private static int CurrentBubbleSizeDip() => App.Settings.Current.UsbBubbleSize switch
    {
        "large" => 64,
        "medium" => 52,
        _ => 40,
    };

    private static double BubbleIconFontSizeFor(int dip) => Math.Round(dip * 0.42);

    private static string DeviceKeyOf(UsbDevice device) =>
        !string.IsNullOrWhiteSpace(device.InstanceId)
            ? device.InstanceId
            : $"disk{device.DiskNumber}:{device.LettersText}";

    /// <summary>
    /// 应用启动 / 打开「显示浮窗」开关时调用：没有 U 盘就什么都不显示；
    /// 已经插着 U 盘则每台显示一个贴边气泡（不主动展开、不抢焦点）。
    /// </summary>
    public static void Initialize()
    {
        try
        {
            if (!App.Settings.Current.UsbFlyoutEnabled) return;

            var dq = App.MainWindow?.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
            if (dq is null) return;

            _ = Task.Run(() =>
            {
                try
                {
                    if (!App.Settings.Current.UsbFlyoutEnabled) return;
                    var devices = UsbDeviceService.Enumerate();
                    if (devices.Count == 0) return;

                    dq.TryEnqueue(() =>
                    {
                        try
                        {
                            if (!App.Settings.Current.UsbFlyoutEnabled) return;
                            foreach (var device in devices)
                            {
                                if (FindWindow(device) is not null) continue;
                                var window = CreateWindow(device);
                                window.AttachQuietDevice(device);
                            }
                        }
                        catch (Exception ex) { AppLog.Exception("usb", ex, "显示 U 盘气泡"); }
                    });
                }
                catch (Exception ex)
                {
                    AppLog.Exception("usb", ex, "枚举已接入 U 盘");
                }
            });
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "初始化 U 盘浮窗");
        }
    }

    /// <summary>设置里的「显示浮窗」开关切换时调用。</summary>
    public static void ApplyEnabled(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                CloseAllWindows();
                return;
            }

            Initialize();
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "切换 U 盘浮窗显示");
        }
    }

    /// <summary>设置里的「气泡大小」切换时调用：立刻应用到所有气泡。</summary>
    public static void ApplyBubbleSize()
    {
        try
        {
            foreach (var window in _windows.ToArray())
            {
                try { window.OnBubbleSizeChanged(); }
                catch (Exception ex) { AppLog.Exception("usb", ex, "应用 U 盘气泡尺寸"); }
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "应用 U 盘气泡尺寸");
        }
    }

    /// <summary>插入 U 盘：展开显示这台设备；最近文档由 <see cref="UsbInsertWatcher"/> 扫描后回填。</summary>
    public static void Show(UsbDevice device, bool recentEnabled)
    {
        try
        {
            if (!App.Settings.Current.UsbFlyoutEnabled) return;

            var window = FindWindow(device);
            if (window is null)
            {
                window = CreateWindow(device);
            }

            window.ShowFromWatcher(device, recentEnabled);
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "显示 U 盘浮窗");
        }
    }

    /// <summary>后台扫描完成，回填最近文档（只认对应设备的结果）。</summary>
    public static void SetFiles(UsbDevice device, IReadOnlyList<UsbRecentFile> files)
    {
        try
        {
            var window = FindWindow(device);
            if (window is null) return;
            // 浮窗自己已经带着文件变动记录扫过一轮时，后台首次扫描的结果可能更旧，别覆盖回去
            if (window._loaded && window._recentMonitor is not null) return;
            window.ApplyFiles(device, files);
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "回填 U 盘最近文档");
        }
    }

    /// <summary>设备被拔出（非浮窗发起弹出）时：只收起这台的窗口，其它 U 盘的窗口不受影响。</summary>
    public static void HideForRemoval(string[] letters)
    {
        try
        {
            if (letters.Length == 0) return;

            foreach (var window in _windows.ToArray())
            {
                var device = window._device;
                if (device is null) continue;

                var match = device.Volumes.Any(v => letters.Any(l =>
                    string.Equals(l, v.Letter.ToString(), StringComparison.OrdinalIgnoreCase)));
                if (!match) continue;
                if (window._ejectInProgress) continue;   // 浮窗自己发起的弹出由自己收尾

                window.CloseSelf();
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "处理 U 盘拔出");
        }
    }

    /// <summary>当前展开着的 U 盘卡片屏幕矩形（端口防撞提醒避让用）。</summary>
    public static IReadOnlyList<RectInt32> GetExpandedScreenRects()
    {
        var list = new List<RectInt32>();
        foreach (var window in _windows)
        {
            try
            {
                if (!window._visible || window._collapsed) continue;
                var r = window._currentRect;
                if (r.Width > 0 && r.Height > 0) list.Add(r);
            }
            catch { }
        }
        return list;
    }

    /// <summary>退出程序时一并关掉，别留浮窗吊住进程。</summary>
    public static void CloseForExit()
    {
        foreach (var window in _windows.ToArray())
        {
            try
            {
                window.StopSlide();
                window.CancelScan();
                window._collapseTimer.Stop();
                window._focusTimer.Stop();
                window.Close();
            }
            catch (Exception ex)
            {
                AppLog.Exception("usb", ex, "关闭 U 盘浮窗");
            }
        }
        _windows.Clear();
    }

    private static UsbArrivalFlyoutWindow? FindWindow(UsbDevice device)
    {
        var key = DeviceKeyOf(device);
        foreach (var window in _windows)
        {
            if (window._deviceKey == key) return window;
        }
        return null;
    }

    private static UsbArrivalFlyoutWindow CreateWindow(UsbDevice device)
    {
        var window = new UsbArrivalFlyoutWindow(device);
        _windows.Add(window);
        return window;
    }

    private static void CloseAllWindows()
    {
        foreach (var window in _windows.ToArray())
        {
            try { window.CloseSelf(); }
            catch (Exception ex) { AppLog.Exception("usb", ex, "关闭 U 盘浮窗"); }
        }
    }

    /// <summary>所有展开中的卡片一起收起。</summary>
    private static void CollapseAll()
    {
        foreach (var window in _windows.ToArray())
        {
            try
            {
                if (window._visible && !window._collapsed) window.CollapseToTab();
            }
            catch (Exception ex) { AppLog.Exception("usb", ex, "收起 U 盘浮窗"); }
        }
    }

    private static void CollapseOthers(UsbArrivalFlyoutWindow keep)
    {
        foreach (var window in _windows.ToArray())
        {
            if (ReferenceEquals(window, keep)) continue;
            try
            {
                if (window._visible && !window._collapsed) window.CollapseToTab();
            }
            catch (Exception ex) { AppLog.Exception("usb", ex, "收起其它 U 盘浮窗"); }
        }
    }

    private static bool IsUsbWindowHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        foreach (var window in _windows)
        {
            if (window._chrome.Hwnd == hwnd) return true;
        }
        return UsbPortReminder.IsTipWindow(hwnd);
    }

    // ── 构造 ──────────────────────────────────────────────────────────────

    private UsbArrivalFlyoutWindow(UsbDevice device)
    {
        _deviceKey = DeviceKeyOf(device);
        InitializeComponent();

        ThemeHost.Apply(Root);
        // 窗口平时是贴边气泡：置顶由 SetTopmost 按状态切换；构造时先不置顶，显示气泡时再置顶
        _chrome = new FlyoutChrome(this, Root, Panel, "U 盘", alwaysOnTop: false);

        LoadBubbleDock();
        UpdateBubbleIconMetrics();

        _collapseTimer = DispatcherQueue.CreateTimer();
        _collapseTimer.IsRepeating = false;
        _collapseTimer.Tick += (_, _) => OnEjectSettled();

        _focusTimer = DispatcherQueue.CreateTimer();
        _focusTimer.IsRepeating = true;
        _focusTimer.Interval = TimeSpan.FromMilliseconds(80);
        _focusTimer.Tick += (_, _) => OnFocusTick();

        Root.ActualThemeChanged += (_, _) =>
        {
            try
            {
                if (_visible && _collapsed) ApplyBubbleShape();
            }
            catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ThemeChanged", ex); }
        };

        Closed += (_, _) =>
        {
            StopSlide();
            CancelScan();
            StopRecentMonitor();
            _collapseTimer.Stop();
            _focusTimer.Stop();
            _windows.Remove(this);
        };
    }

    // ── 设备绑定 / 内容 ───────────────────────────────────────────────────

    private void ShowFromWatcher(UsbDevice device, bool recentEnabled)
    {
        BindDevice(device, recentEnabled, loading: true);

        if (!_visible) ShowBubbleInitial();
        if (_collapsed) ExpandFromTab(); else UpdateExpandedLayout();
    }

    private void AttachQuietDevice(UsbDevice device)
    {
        if (_visible) return;
        BindDevice(device, App.Settings.Current.UsbRecentFilesEnabled, loading: false);
        ShowBubbleInitial();
    }

    private void BindDevice(UsbDevice device, bool recentEnabled, bool loading)
    {
        CancelCollapseTimer();
        CancelScan();
        StopRecentMonitor();
        _deviceEpoch++;
        _openEpoch++;
        _opening = false;

        _device = device;
        _deviceKey = DeviceKeyOf(device);
        _recentEnabled = recentEnabled;
        _recentDirty = false;
        if (recentEnabled) StartRecentMonitor(device);
        _files = new List<UsbRecentFile>();
        _rows = new List<UsbFlyoutFileRow>();
        _loading = recentEnabled && loading;
        // 启动时静默挂上的气泡还没扫过最近文档：_loaded 必须留着 false，
        // 等点开气泡时 EnsureRecentLoaded 才会真正去扫（否则列表直接显示空）。
        _loaded = !recentEnabled;
        _showAll = false;
        _ejectInProgress = false;

        TitleText.Text = "已接入 U 盘";
        DeviceLine.Text = BuildDeviceLine(device);

        if (device.TotalBytes > 0)
        {
            var used = Math.Max(0, device.TotalBytes - device.FreeBytes);
            var pct = Math.Clamp(used * 100.0 / device.TotalBytes, 0, 100);
            CapacityLine.Text = $"{device.LettersText}　·　已用 {UsbDevice.FormatSize(used)} / 共 {UsbDevice.FormatSize(device.TotalBytes)}";
            CapacityBar.Value = pct;
            CapacityBar.Visibility = Visibility.Visible;
        }
        else
        {
            CapacityLine.Text = device.LettersText;
            CapacityBar.Value = 0;
            CapacityBar.Visibility = Visibility.Collapsed;
        }

        StatusBar.IsOpen = false;
        SetBusy(false);
        CollapseButton.IsEnabled = true;
        EjectButton.IsEnabled = true;
        OpenDriveButton.IsEnabled = true;

        ApplyRecentState();
    }

    private static string BuildDeviceLine(UsbDevice device)
    {
        var label = device.Volumes.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.Label))?.Label?.Trim() ?? "";
        if (label.Length == 0 || string.Equals(label, device.Name, StringComparison.OrdinalIgnoreCase))
            return device.Name;
        return $"{label}（{device.Name}）";
    }

    private void ApplyFiles(UsbDevice device, IReadOnlyList<UsbRecentFile> files, bool preserveShowAll = false)
    {
        if (!ReferenceEquals(_device, device)) return;

        _loading = false;
        _loaded = true;
        _files = files?.ToList() ?? new List<UsbRecentFile>();
        _rows = _files.Select(f => new UsbFlyoutFileRow { File = f }).ToList();
        if (!preserveShowAll) _showAll = false;
        else if (_showAll && _rows.Count <= CollapsedRows) _showAll = false;
        ApplyRecentState();

        if (_visible && !_collapsed) UpdateExpandedLayout();
    }

    // ── 最近文档实时监听（重命名 / 移入 U 盘） ──────────────────────────

    private void StartRecentMonitor(UsbDevice device)
    {
        StopRecentMonitor();
        try
        {
            var roots = device.Volumes.Select(v => v.RootPath).ToList();
            var monitor = new UsbRecentMonitor(roots);
            monitor.Changed += OnRecentMonitorChanged;
            _recentMonitor = monitor;
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, $"监听「{device.Name}」文件变动");
        }
    }

    private void StopRecentMonitor()
    {
        var monitor = _recentMonitor;
        _recentMonitor = null;
        if (monitor is null) return;
        monitor.Changed -= OnRecentMonitorChanged;
        try { monitor.Dispose(); } catch { }
    }

    private void OnRecentMonitorChanged(UsbRecentMonitor monitor)
    {
        try
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ReferenceEquals(_recentMonitor, monitor)) return;
                if (_device is null || !_recentEnabled) return;

                _recentDirty = true;
                if (_visible && !_collapsed) StartLiveRescan();
            });
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:OnRecentMonitorChanged", ex);
        }
    }

    /// <summary>已经展开 / 加载过时收到文件变动：静默重扫（不闪「正在整理」），保持列表位置。</summary>
    private void StartLiveRescan()
    {
        if (_device is null || !_recentEnabled || _recentMonitor is null) return;
        StartScan(_device, silent: true);
    }

    private void ApplyRecentState()
    {
        RecentSection.Visibility = _recentEnabled ? Visibility.Visible : Visibility.Collapsed;

        if (_recentEnabled)
        {
            RecentProgress.IsActive = _loading;
            RecentLoading.Visibility = _loading ? Visibility.Visible : Visibility.Collapsed;
            RefreshListHeight();

            if (_loading)
            {
                RecentEmpty.Visibility = Visibility.Collapsed;
                RecentScroll.Visibility = Visibility.Collapsed;
                RecentMoreButton.Visibility = Visibility.Collapsed;
                RecentCountText.Text = "";
            }
            else
            {
                RecentCountText.Text = _files.Count > 0 ? $"共 {_files.Count} 个" : "";

                if (_files.Count == 0)
                {
                    RecentEmpty.Visibility = Visibility.Visible;
                    RecentScroll.Visibility = Visibility.Collapsed;
                    RecentMoreButton.Visibility = Visibility.Collapsed;
                    RecentList.ItemsSource = null;
                }
                else
                {
                    RecentEmpty.Visibility = Visibility.Collapsed;
                    var shown = _showAll ? _rows : _rows.Take(CollapsedRows).ToList();
                    RecentList.ItemsSource = shown;
                    RecentScroll.Visibility = Visibility.Visible;

                    if (_rows.Count > CollapsedRows)
                    {
                        RecentMoreButton.Visibility = Visibility.Visible;
                        RecentMoreButton.Content = _showAll ? "收起" : $"查看全部 {_rows.Count} 个";
                    }
                    else
                    {
                        RecentMoreButton.Visibility = Visibility.Collapsed;
                    }
                }
            }
        }

        // 内容高度变化会让卡片变高 / 变矮：展开态跟着调窗口，收起态保持气泡不动、窗口透明边跟着量
        if (_visible)
        {
            if (_collapsed && !_animating) SyncCollapsedGeometry();
            else if (!_collapsed) UpdateExpandedLayout();
        }
    }

    private double ComputeListMaxHeightDip()
    {
        try
        {
            var workDip = DisplayArea.Primary.WorkArea.Height / _chrome.Scale;
            // 扣掉底边留白与卡片自身固定高度（标题 / 容量条 / 分区头 / 按钮 / 内边距约 240dip），
            // 余下全给最近文档，默认 10 条不滚动；矮屏自动缩到可滚动。
            return Math.Clamp(workDip - MarginDip - 240, 160, ListMaxHeightDip);
        }
        catch
        {
            return ListMaxHeightDip;
        }
    }

    /// <summary>最近文档列表高度：有结果/错误提示条时预留它的位置，避免卡片顶出工作区。</summary>
    private void RefreshListHeight()
    {
        if (!_recentEnabled) return;
        var max = ComputeListMaxHeightDip();
        if (StatusBar.IsOpen) max = Math.Max(120, max - 92);
        if (BusyPanel.Visibility == Visibility.Visible) max = Math.Max(120, max - 30);
        RecentScroll.MaxHeight = max;
    }

    private void EnsureRecentLoaded()
    {
        if (_device is null || _loaded || _loading || !_recentEnabled) return;

        _loading = true;
        _showAll = false;
        ApplyRecentState();
        StartOwnScan(_device);
    }

    private void StartOwnScan(UsbDevice device) => StartScan(device, silent: false);

    private void StartScan(UsbDevice device, bool silent)
    {
        CancelScan();
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        var epoch = _deviceEpoch;
        _recentDirty = false;
        var activity = _recentMonitor?.ActivitySnapshot();

        _scanTask = Task.Run(() =>
        {
            List<UsbRecentFile> files;
            try
            {
                var roots = device.Volumes.Select(v => v.RootPath).ToList();
                files = UsbRecentFiles.Scan(
                    roots,
                    DateTime.Now - UsbRecentFiles.Window,
                    UsbRecentFiles.MaxItems,
                    cts.Token,
                    activity);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                AppLog.Exception("usb", ex, $"扫描「{device.Name}」最近文档");
                files = new List<UsbRecentFile>();
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (epoch != _deviceEpoch || !ReferenceEquals(_scanCts, cts) || cts.IsCancellationRequested) return;
                _scanCts = null;
                ApplyFiles(device, files, preserveShowAll: silent && _loaded);
            });
        });
    }

    private void ClearDeviceInternal()
    {
        CancelScan();
        StopRecentMonitor();
        _deviceEpoch++;
        _openEpoch++;
        _opening = false;
        _device = null;
        _recentDirty = false;
        _files = new List<UsbRecentFile>();
        _rows = new List<UsbFlyoutFileRow>();
        _loading = false;
        _loaded = false;
        _ejectInProgress = false;
    }

    private static bool DeviceStillPresent(UsbDevice device) =>
        device.Volumes.Count > 0 && device.Volumes.Any(v => Directory.Exists(v.RootPath));

    // ── 气泡 / 卡片几何 ───────────────────────────────────────────────────

    private void LoadBubbleDock()
    {
        try
        {
            var raw = App.Settings.Current.UsbBubbleDock;
            if (string.IsNullOrWhiteSpace(raw)) return;

            var parts = raw.Split(':');
            if (parts.Length != 2) return;

            var edge = parts[0].Trim().ToLowerInvariant();
            if (edge is not ("left" or "right" or "top" or "bottom")) return;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio)) return;

            _bubbleEdge = edge;
            _bubbleRatio = Math.Clamp(ratio, 0.0, 1.0);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:LoadBubbleDock", ex);
        }
    }

    private void SaveBubbleDock()
    {
        try
        {
            if (double.IsNaN(_bubbleRatio)) return;
            App.Settings.Current.UsbBubbleDock =
                $"{_bubbleEdge}:{_bubbleRatio.ToString("0.###", CultureInfo.InvariantCulture)}";
            App.Settings.Save();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SaveBubbleDock", ex);
        }
    }

    private int BubbleSizePx() => (int)Math.Round(CurrentBubbleSizeDip() * _chrome.Scale);

    private int CardWidthPx() => (int)Math.Round(PanelWidthDip * _chrome.Scale);

    private double MeasureCardHeightDip()
    {
        try
        {
            ContentHost.Measure(new Size(PanelWidthDip - 2, double.PositiveInfinity));
            var desired = ContentHost.DesiredSize.Height;
            if (desired > 0) return Math.Max(desired + 2, MinHeightDip);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:MeasureCardHeightDip", ex);
        }
        return MinHeightDip;
    }

    /// <summary>按停靠边与比例求气泡的屏幕矩形（NaN = 默认贴右下、距底 20dip）。</summary>
    private RectInt32 DockBubbleRect(string edge, double ratio, int size)
    {
        var work = DisplayArea.Primary.WorkArea;
        var margin = (int)Math.Round(MarginDip * _chrome.Scale);

        if (edge is "left" or "right")
        {
            var travel = Math.Max(0, work.Height - size);
            var y = double.IsNaN(ratio)
                ? work.Y + work.Height - margin - size
                : work.Y + (int)Math.Round(ratio * travel);
            y = Math.Clamp(y, work.Y, work.Y + travel);
            var x = edge == "left" ? work.X : work.X + work.Width - size;
            return new RectInt32(x, y, size, size);
        }

        var wTravel = Math.Max(0, work.Width - size);
        var bx = double.IsNaN(ratio)
            ? work.X + work.Width - margin - size
            : work.X + (int)Math.Round(ratio * wTravel);
        bx = Math.Clamp(bx, work.X, work.X + wTravel);
        var by = edge == "top" ? work.Y : work.Y + work.Height - size;
        return new RectInt32(bx, by, size, size);
    }

    /// <summary>
    /// 气泡对应的卡片窗口矩形：卡片贴着停靠边那一侧（无缝隙），气泡落在卡片四个角之一，
    /// 这样窗口区域能从气泡形状平滑长成整张卡片。
    /// </summary>
    private RectInt32 CardRectForBubble(string edge, RectInt32 bubble, int w, int h)
    {
        var work = DisplayArea.Primary.WorkArea;
        int x, y;

        if (edge is "left" or "right")
        {
            x = edge == "left" ? work.X : work.X + work.Width - w;
            y = bubble.Y + bubble.Height - h;                 // 默认向上展开（气泡在卡片底角）
            if (y < work.Y) y = bubble.Y;                      // 上方放不下就向下展开（气泡在卡片顶角）
            y = Math.Clamp(y, work.Y, Math.Max(work.Y, work.Y + work.Height - h));
        }
        else
        {
            y = edge == "top" ? work.Y : work.Y + work.Height - h;
            x = bubble.X + bubble.Width - w;                   // 默认向左展开（气泡在卡片右角）
            if (x < work.X) x = bubble.X;
            x = Math.Clamp(x, work.X, Math.Max(work.X, work.X + work.Width - w));
        }

        return new RectInt32(x, y, w, h);
    }

    private RectInt32 LocalBubbleRect()
    {
        var local = new RectInt32(
            _bubbleRect.X - _currentRect.X,
            _bubbleRect.Y - _currentRect.Y,
            _bubbleRect.Width,
            _bubbleRect.Height);
        return local;
    }

    private Point BubbleIconCenterDip()
    {
        var scale = _chrome.Scale;
        var local = LocalBubbleRect();
        return new Point((local.X + local.Width / 2.0) / scale, (local.Y + local.Height / 2.0) / scale);
    }

    private Point CardIconCenterDip()
    {
        try
        {
            var p = CardIcon.TransformToVisual(Root).TransformPoint(
                new Point(CardIcon.ActualWidth / 2.0, CardIcon.ActualHeight / 2.0));
            if (p.X > 0 && p.Y > 0) return p;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:CardIconCenterDip", ex);
        }
        return new Point(27, 27);
    }

    private RectInt32 BubbleRectOrDock()
    {
        if (_bubbleRect.Width > 0) return _bubbleRect;
        return DockBubbleRect(_bubbleEdge, _bubbleRatio, BubbleSizePx());
    }

    /// <summary>多台 U 盘时让新气泡沿同一条边错开，别叠在一起。</summary>
    private void AvoidOverlapWithSiblings()
    {
        if (_windows.Count <= 1) return;

        try
        {
            var scale = _chrome.Scale;
            var size = BubbleSizePx();
            var work = DisplayArea.Primary.WorkArea;
            var gap = (int)Math.Round(10 * scale);
            var step = size + gap;
            var vertical = _bubbleEdge is "left" or "right";
            var travel = vertical ? Math.Max(0, work.Height - size) : Math.Max(0, work.Width - size);
            if (travel <= 0) return;

            var baseRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);
            var basePos = vertical ? baseRect.Y - work.Y : baseRect.X - work.X;

            bool Overlaps(RectInt32 r)
            {
                foreach (var w in _windows)
                {
                    if (ReferenceEquals(w, this)) continue;
                    var o = w.BubbleRectOrDock();
                    if (o.Width <= 0) continue;
                    if (r.X < o.X + o.Width && o.X < r.X + r.Width &&
                        r.Y < o.Y + o.Height && o.Y < r.Y + r.Height)
                        return true;
                }
                return false;
            }

            for (var i = 1; i <= 40; i++)
            {
                for (var dir = -1; dir <= 1; dir += 2)
                {
                    var pos = basePos + dir * i * step;
                    if (pos < 0 || pos > travel) continue;

                    var rect = vertical
                        ? new RectInt32(baseRect.X, work.Y + pos, size, size)
                        : new RectInt32(work.X + pos, baseRect.Y, size, size);
                    if (Overlaps(rect)) continue;

                    _bubbleRatio = Math.Clamp(pos / (double)travel, 0.0, 1.0);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:AvoidOverlapWithSiblings", ex);
        }
    }

    // ── 显示 / 收起 ───────────────────────────────────────────────────────

    private void ShowBubbleInitial()
    {
        _collapsed = true;
        _animating = false;
        _dirtyLayout = false;
        _hadFocus = false;
        StopFocusWatch();

        var scale = _chrome.Scale;
        var size = BubbleSizePx();
        _bubbleRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);
        AvoidOverlapWithSiblings();
        _bubbleRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);

        var w = CardWidthPx();
        var h = (int)Math.Round(MeasureCardHeightDip() * scale);
        _currentRect = CardRectForBubble(_bubbleEdge, _bubbleRect, w, h);

        PrepareCollapsedVisuals();
        PositionBubbleOverlay();

        // ⚠️ 窗口现在按卡片大小显示，必须在显示之前就裁成气泡形状，否则会闪一帧整张卡片
        ApplyBubbleShape();
        _chrome.Present(new PointInt32(_currentRect.X, _currentRect.Y), _currentRect.Width, _currentRect.Height, activate: false);
        _visible = true;
        _chrome.Finish(Root.ActualTheme == ElementTheme.Dark);   // ⚠️ 显示之后再调
        SetTopmost(true);

        // ⚠️ 首次显示后量一次真实内容高度：内容可能刚放进来，手工 Measure 只拿到估高
        try { Root.UpdateLayout(); } catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ShowBubbleInitial", ex); }
        SyncCollapsedGeometry();

        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (!_visible || !_collapsed || _animating) return;
                Root.UpdateLayout();
                SyncCollapsedGeometry();
            }
            catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ShowBubbleInitial(2)", ex); }
        });
    }

    private void UpdateBubbleIconMetrics()
    {
        var dip = CurrentBubbleSizeDip();
        ExpandButton.Width = dip;
        ExpandButton.Height = dip;
        BubbleIcon.FontSize = BubbleIconFontSizeFor(dip);
    }

    private void PrepareCollapsedVisuals()
    {
        ContentHost.Opacity = 0;
        ContentHost.IsHitTestVisible = false;
        CardIcon.Opacity = 1;
        FlyingIcon.Visibility = Visibility.Collapsed;
        ExpandButton.Visibility = Visibility.Visible;
        StatusBar.IsOpen = false;
        UpdateBubbleIconMetrics();
        RefreshListHeight();
    }

    private void PackBubbleVisuals()
    {
        PrepareCollapsedVisuals();
        PositionBubbleOverlay();
    }

    private void PositionBubbleOverlay()
    {
        var scale = _chrome.Scale;
        var local = LocalBubbleRect();
        Canvas.SetLeft(ExpandButton, local.X / scale);
        Canvas.SetTop(ExpandButton, local.Y / scale);
    }

    /// <summary>收起态同步卡片窗口尺寸（窗口保持卡片大小，可见部分由气泡区域裁出来）。</summary>
    private void SyncCollapsedGeometry()
    {
        if (!_visible || !_collapsed || _animating) return;

        var scale = _chrome.Scale;
        var w = CardWidthPx();
        var h = (int)Math.Round(MeasureCardHeightDip() * scale);
        var card = CardRectForBubble(_bubbleEdge, _bubbleRect, w, h);

        var changed = card.X != _currentRect.X || card.Y != _currentRect.Y ||
                      card.Width != _currentRect.Width || card.Height != _currentRect.Height;
        _currentRect = card;
        if (changed) ApplyRect(card);

        PositionBubbleOverlay();
        ApplyBubbleShape();
    }

    private void ExpandFromTab()
    {
        if (!_visible) ShowBubbleInitial();
        if (!_collapsed) return;

        CollapseOthers(this);
        CancelCollapseTimer();
        StopSlide();
        _dirtyLayout = false;
        _openEpoch++;
        _opening = false;

        var scale = _chrome.Scale;
        var bubPx = BubbleSizePx();

        // 用当前内容高度把窗口放到卡片矩形上（气泡屏幕位置不动）
        var w = CardWidthPx();
        var h = (int)Math.Round(MeasureCardHeightDip() * scale);
        var card = CardRectForBubble(_bubbleEdge, _bubbleRect, w, h);
        _currentRect = card;
        ApplyRect(card);
        try { Root.UpdateLayout(); } catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ExpandFromTab", ex); }

        var fromLocal = LocalBubbleRect();
        var toLocal = new RectInt32(0, 0, card.Width, card.Height);

        _collapsed = false;
        SetTopmost(false);
        WindowChrome.SetRounded(_chrome.Hwnd, false);   // 动画期间用窗口区域裁形状

        ExpandButton.Visibility = Visibility.Collapsed;
        CardIcon.Opacity = 0;
        ContentHost.Opacity = 0;
        ContentHost.IsHitTestVisible = false;
        FlyingIcon.Visibility = Visibility.Visible;

        // 先把区域校正成起始气泡形状（窗口尺寸刚变过）
        ApplyRegion(BuildMorphRegion(fromLocal, _bubbleEdge, bubPx / 2));

        var fromCenter = BubbleIconCenterDip();
        var toCenter = CardIconCenterDip();
        var fromFont = BubbleIconFontSizeFor(CurrentBubbleSizeDip());
        const double toFont = 20.0;
        SetFlyingIcon(fromCenter, fromFont);

        BringToFrontNoActivate();
        RefreshListHeight();

        Tween(ExpandMs, EaseOutCubic, t =>
        {
            var rect = LerpRect(fromLocal, toLocal, t);
            var radius = (int)Math.Round(bubPx / 2.0 + (8 * scale - bubPx / 2.0) * t);
            ApplyRegion(BuildMorphRegion(rect, _bubbleEdge, radius));

            SetFlyingIcon(LerpPoint(fromCenter, toCenter, t), fromFont + (toFont - fromFont) * t);
            ContentHost.Opacity = Math.Clamp((t - 0.30) / 0.70, 0, 1);
        }, () =>
        {
            if (!_visible || _collapsed) return;

            ApplyExpandedShape();   // 撤掉区域，交回系统圆角（恢复 DWM 圆角与阴影）
            FlyingIcon.Visibility = Visibility.Collapsed;
            CardIcon.Opacity = 1;
            ContentHost.Opacity = 1;
            ContentHost.IsHitTestVisible = true;

            if (_dirtyLayout)
            {
                _dirtyLayout = false;
                UpdateExpandedLayout();
            }

            BeginFocusWatch();
        });
    }

    private void CollapseToTab(bool clearDevice = false)
    {
        if (!_visible)
        {
            if (clearDevice) ClearDeviceInternal();
            return;
        }

        CancelCollapseTimer();

        if (_collapsed)
        {
            if (clearDevice) ClearDeviceInternal();
            return;
        }

        StopSlide();
        StopFocusWatch();
        _dirtyLayout = false;
        _openEpoch++;
        _opening = false;
        if (clearDevice) ClearDeviceInternal();

        var scale = _chrome.Scale;
        var bubPx = BubbleSizePx();
        var w = CardWidthPx();
        var h = (int)Math.Round(MeasureCardHeightDip() * scale);
        var card = CardRectForBubble(_bubbleEdge, _bubbleRect, w, h);
        _currentRect = card;
        ApplyRect(card);
        try { Root.UpdateLayout(); } catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:CollapseToTab", ex); }

        _collapsed = true;
        SetTopmost(true);

        var fromLocal = new RectInt32(0, 0, card.Width, card.Height);
        var toLocal = LocalBubbleRect();
        var startOpacity = ContentHost.Opacity;

        WindowChrome.SetRounded(_chrome.Hwnd, false);
        ApplyRegion(BuildRoundedRegion(fromLocal, (int)Math.Round(8 * scale)));

        var fromCenter = CardIconCenterDip();
        var toCenter = BubbleIconCenterDip();
        const double fromFont = 20.0;
        var toFont = BubbleIconFontSizeFor(CurrentBubbleSizeDip());
        SetFlyingIcon(fromCenter, fromFont);

        CardIcon.Opacity = 0;
        ContentHost.IsHitTestVisible = false;
        ExpandButton.Visibility = Visibility.Collapsed;
        FlyingIcon.Visibility = Visibility.Visible;

        Tween(CollapseMs, EaseInOutCubic, t =>
        {
            var rect = LerpRect(fromLocal, toLocal, t);
            var radius = (int)Math.Round(8 * scale + (bubPx / 2.0 - 8 * scale) * t);
            ApplyRegion(BuildMorphRegion(rect, _bubbleEdge, radius));

            SetFlyingIcon(LerpPoint(fromCenter, toCenter, t), fromFont + (toFont - fromFont) * t);
            ContentHost.Opacity = Math.Max(0, startOpacity * (1 - t * 1.6));
        }, () =>
        {
            if (!_visible) return;
            PackBubbleVisuals();
            ApplyBubbleShape();
        });
    }

    private void UpdateExpandedLayout()
    {
        if (!_visible || _collapsed) return;
        if (_animating)
        {
            _dirtyLayout = true;
            return;
        }

        _dirtyLayout = false;

        var scale = _chrome.Scale;
        var w = CardWidthPx();
        var h = (int)Math.Round(MeasureCardHeightDip() * scale);
        var card = CardRectForBubble(_bubbleEdge, _bubbleRect, w, h);

        var changed = card.X != _currentRect.X || card.Y != _currentRect.Y ||
                      card.Width != _currentRect.Width || card.Height != _currentRect.Height;
        if (!changed) return;

        var from = _currentRect;
        var deltaH = Math.Abs(card.Height - from.Height);
        // 展开态的内容高度变化（如最近文档扫描完成回填、状态条出现）逐帧过渡窗口高度，不再一下突变；
        // 宽度不一致或高度差过大（异常测量）时直接落位。
        if (from.Width != card.Width || deltaH < 2 || deltaH > 900 * scale)
        {
            _currentRect = card;
            ApplyRect(card);
            return;
        }

        Tween(ResizeMs, EaseOutCubic, t => ApplyRect(LerpRect(from, card, t)), () =>
        {
            if (!_visible || _collapsed) return;
            ApplyRect(card);
            if (_dirtyLayout)
            {
                _dirtyLayout = false;
                UpdateExpandedLayout();
            }
        });
    }

    private void SetBusy(bool busy)
    {
        BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyRing.IsActive = busy;
    }

    private void OnBubbleSizeChanged()
    {
        try
        {
            UpdateBubbleIconMetrics();
            if (!_visible) return;

            var size = BubbleSizePx();
            _bubbleRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);

            if (_animating)
            {
                StopSlide();
                _animating = false;
            }

            if (_collapsed)
            {
                AvoidOverlapWithSiblings();
                _bubbleRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);
                SyncCollapsedGeometry();
            }
            else
            {
                UpdateExpandedLayout();
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:OnBubbleSizeChanged", ex);
        }
    }

    private void CloseSelf()
    {
        try { HideAll(); }
        catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:CloseSelf", ex); }
        try { Close(); }
        catch (Exception ex) { AppLog.Exception("usb", ex, "关闭 U 盘浮窗"); }
    }

    private void HideAll()
    {
        StopSlide();
        StopFocusWatch();
        ClearDeviceInternal();
        CancelCollapseTimer();
        try
        {
            WindowChrome.ClearRoundRegion(_chrome.Hwnd);
            WindowChrome.SetRounded(_chrome.Hwnd, true);
        }
        catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:HideAll", ex); }

        if (_visible) _chrome.HideDirect();
        _visible = false;
        _collapsed = true;
        _animating = false;
        _dirtyLayout = false;
        _pressingBubble = false;
        _draggingBubble = false;
        _openEpoch++;
        _opening = false;
        StatusBar.IsOpen = false;
    }

    private void ApplyRect(RectInt32 rect)
    {
        _currentRect = rect;
        _ = SetWindowPos(_chrome.Hwnd, HwndTop, rect.X, rect.Y, rect.Width, rect.Height,
            SwpNoZOrder | SwpNoActivate);
    }

    private void BringToFrontNoActivate()
    {
        try
        {
            _ = SetWindowPos(_chrome.Hwnd, HwndTop, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:BringToFrontNoActivate", ex);
        }
    }

    private void SetTopmost(bool topmost)
    {
        try
        {
            _ = SetWindowPos(_chrome.Hwnd, topmost ? HwndTopmost : HwndNotTopmost,
                0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SetTopmost", ex);
        }
    }

    // ── 窗口形状 ──────────────────────────────────────────────────────────

    private void ApplyExpandedShape()
    {
        try
        {
            WindowChrome.ClearRoundRegion(_chrome.Hwnd);
            WindowChrome.SetRounded(_chrome.Hwnd, true);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyExpandedShape", ex);
        }
    }

    private void ApplyRegion(IntPtr rgn)
    {
        if (rgn == IntPtr.Zero) return;
        try
        {
            if (SetWindowRgn(_chrome.Hwnd, rgn, true) == 0)
            {
                DeleteObject(rgn);
                AppLog.Warn("usb", "设置 U 盘浮窗区域失败");
            }
        }
        catch (Exception ex)
        {
            DeleteObject(rgn);
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyRegion", ex);
        }
    }

    /// <summary>气泡形状：贴边一侧平直，朝屏幕内一侧为半圆（D 形）。坐标是窗口内局部坐标。</summary>
    private void ApplyBubbleShape()
    {
        try
        {
            var local = LocalBubbleRect();
            if (local.Width <= 0 || local.Height <= 0) return;

            // Win11 上 DWM 自带的 8px 圆角做不出半圆凹凸，先关掉它，再用窗口区域裁剪
            WindowChrome.SetRounded(_chrome.Hwnd, false);
            var rgn = BuildBubbleRegion(local.X, local.Y, local.Width, local.Height, _bubbleEdge);
            if (rgn == IntPtr.Zero) return;
            ApplyRegion(rgn);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyBubbleShape", ex);
        }
    }

    private static IntPtr BuildBubbleRegion(int left, int top, int w, int h, string edge)
    {
        // 整圆（圆角椭圆 = 整窗宽高）+ 贴边半幅实心矩形合并 → 贴边侧平直、另一侧整半圆
        var full = CreateRoundRectRgn(left, top, left + w + 1, top + h + 1, w + 1, h + 1);
        if (full == IntPtr.Zero) return IntPtr.Zero;

        var flat = edge switch
        {
            "left" => CreateRectRgn(left, top, left + w / 2 + 1, top + h + 1),
            "top" => CreateRectRgn(left, top, left + w + 1, top + h / 2 + 1),
            "bottom" => CreateRectRgn(left, top + h / 2, left + w + 1, top + h + 1),
            _ => CreateRectRgn(left + w / 2, top, left + w + 1, top + h + 1),
        };
        if (flat == IntPtr.Zero)
        {
            DeleteObject(full);
            return IntPtr.Zero;
        }

        return CombineRegions(full, flat);
    }

    private static IntPtr BuildRoundedRegion(RectInt32 rect, int radius)
    {
        var r = Math.Clamp(radius, 0, Math.Min(rect.Width, rect.Height) / 2);
        var rgn = CreateRoundRectRgn(rect.X, rect.Y, rect.X + rect.Width + 1, rect.Y + rect.Height + 1, r * 2, r * 2);
        return rgn;
    }

    /// <summary>展开 / 收起中间帧：圆角矩形向贴边一侧补方，从气泡 D 形过渡到整张卡片。</summary>
    private static IntPtr BuildMorphRegion(RectInt32 rect, string edge, int radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return IntPtr.Zero;

        var full = BuildRoundedRegion(rect, radius);
        if (full == IntPtr.Zero) return IntPtr.Zero;

        var l = rect.X;
        var t = rect.Y;
        var w = rect.Width;
        var h = rect.Height;
        var flat = edge switch
        {
            "left" => CreateRectRgn(l, t, l + w / 2 + 1, t + h + 1),
            "top" => CreateRectRgn(l, t, l + w + 1, t + h / 2 + 1),
            "bottom" => CreateRectRgn(l, t + h / 2, l + w + 1, t + h + 1),
            _ => CreateRectRgn(l + w / 2, t, l + w + 1, t + h + 1),
        };
        if (flat == IntPtr.Zero)
        {
            DeleteObject(full);
            return IntPtr.Zero;
        }

        return CombineRegions(full, flat);
    }

    private static IntPtr CombineRegions(IntPtr a, IntPtr b)
    {
        var dest = CreateRectRgn(0, 0, 0, 0);
        if (dest == IntPtr.Zero)
        {
            DeleteObject(a);
            DeleteObject(b);
            return IntPtr.Zero;
        }

        var ok = CombineRgn(dest, a, b, RgnOr);
        DeleteObject(a);
        DeleteObject(b);
        if (ok == 0)
        {
            DeleteObject(dest);
            return IntPtr.Zero;
        }
        return dest;
    }

    // ── 气泡交互（照 ToolSidebarWindow.Drag.cs 的折叠条：普通 Grid 接 XAML 指针事件） ──
    // ⚠️ 别用 Button：Button 自带的 Click 会在松手时抢先触发，把拖动误判成单击；
    //    也别用窗口 WM_LBUTTONDOWN：WinUI 3 的鼠标输入走 WM_POINTER，收不到这些消息。

    private void Bubble_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_visible || !_collapsed || _pressingBubble) return;
        try
        {
            if (!GetCursorPos(out var p)) return;
            _pressingBubble = true;
            _draggingBubble = false;
            _pressCursor = new PointInt32(p.X, p.Y);
            _pressBubbleRect = _bubbleRect;
            _localOffsetAtPress = new PointInt32(
                _bubbleRect.X - _currentRect.X,
                _bubbleRect.Y - _currentRect.Y);
            if (sender is UIElement u) u.CapturePointer(e.Pointer);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerPressed", ex);
        }
    }

    private void Bubble_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble || !_visible || !_collapsed) return;
        try
        {
            if (!GetCursorPos(out var p)) return;

            var dx = p.X - _pressCursor.X;
            var dy = p.Y - _pressCursor.Y;
            // 与侧边栏折叠条一致：鼠标累计位移到 8px 才算拖动，否则仍算单击
            if (!_draggingBubble)
            {
                if (Math.Abs(dx) + Math.Abs(dy) < 8) return;
                _draggingBubble = true;
            }

            var work = DisplayArea.Primary.WorkArea;
            var w = _pressBubbleRect.Width;
            var h = _pressBubbleRect.Height;
            var x = Math.Clamp(_pressBubbleRect.X + dx, work.X, Math.Max(work.X, work.X + work.Width - w));
            var y = Math.Clamp(_pressBubbleRect.Y + dy, work.Y, Math.Max(work.Y, work.Y + work.Height - h));

            _bubbleRect = new RectInt32(x, y, w, h);
            var win = new RectInt32(
                x - _localOffsetAtPress.X,
                y - _localOffsetAtPress.Y,
                _currentRect.Width,
                _currentRect.Height);
            ApplyRect(win);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerMoved", ex);
        }
    }

    private void Bubble_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble) return;
        var wasDragging = _draggingBubble;
        _pressingBubble = false;
        _draggingBubble = false;
        try
        {
            try { if (sender is UIElement u) u.ReleasePointerCapture(e.Pointer); } catch { }
            e.Handled = true;
            if (!_visible || !_collapsed) return;

            if (wasDragging) SnapBubbleToNearestEdge();
            else ExpandNow();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerReleased", ex);
        }
    }

    private void Bubble_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble) return;
        var wasDragging = _draggingBubble;
        _pressingBubble = false;
        _draggingBubble = false;
        try
        {
            if (wasDragging && _visible && _collapsed) SnapBubbleToNearestEdge();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerCaptureLost", ex);
        }
    }

    private void SnapBubbleToNearestEdge()
    {
        if (!_visible || !_collapsed) return;

        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var fromBubble = _bubbleRect;
            var w = fromBubble.Width;
            var h = fromBubble.Height;

            var dl = fromBubble.X - work.X;
            var dr = work.X + work.Width - (fromBubble.X + w);
            var dt = fromBubble.Y - work.Y;
            var db = work.Y + work.Height - (fromBubble.Y + h);

            string edge;
            if (dl <= dr && dl <= dt && dl <= db) edge = "left";
            else if (dr <= dt && dr <= db) edge = "right";
            else if (dt <= db) edge = "top";
            else edge = "bottom";

            RectInt32 targetBubble;
            double ratio;
            if (edge is "left" or "right")
            {
                var travel = Math.Max(1, work.Height - h);
                var y = Math.Clamp(fromBubble.Y, work.Y, work.Y + travel);
                targetBubble = new RectInt32(edge == "left" ? work.X : work.X + work.Width - w, y, w, h);
                ratio = (double)(y - work.Y) / travel;
            }
            else
            {
                var travel = Math.Max(1, work.Width - w);
                var x = Math.Clamp(fromBubble.X, work.X, work.X + travel);
                targetBubble = new RectInt32(x, edge == "top" ? work.Y : work.Y + work.Height - h, w, h);
                ratio = (double)(x - work.X) / travel;
            }

            var scale = _chrome.Scale;
            var cardW = CardWidthPx();
            var cardH = (int)Math.Round(MeasureCardHeightDip() * scale);
            var targetCard = CardRectForBubble(edge, targetBubble, cardW, cardH);
            var localBubble = new RectInt32(
                targetBubble.X - targetCard.X,
                targetBubble.Y - targetCard.Y,
                w, h);

            _bubbleEdge = edge;
            _bubbleRatio = Math.Clamp(ratio, 0.0, 1.0);

            // 气泡局部位置固定为目标停靠形状，窗口位置每帧倒推，让气泡从松手处滑到吸附点
            var setLeft = localBubble.X / scale;
            var setTop = localBubble.Y / scale;
            Canvas.SetLeft(ExpandButton, setLeft);
            Canvas.SetTop(ExpandButton, setTop);

            var fromX = fromBubble.X;
            var fromY = fromBubble.Y;
            var toX = targetBubble.X;
            var toY = targetBubble.Y;

            Tween(SnapMs, EaseOutCubic, t =>
            {
                var bx = (int)Math.Round(fromX + (toX - fromX) * t);
                var by = (int)Math.Round(fromY + (toY - fromY) * t);
                _bubbleRect = new RectInt32(bx, by, w, h);
                ApplyRect(new RectInt32(bx - localBubble.X, by - localBubble.Y, cardW, cardH));
                ApplyRegion(BuildBubbleRegion(localBubble.X, localBubble.Y, localBubble.Width, localBubble.Height, edge));
            }, () =>
            {
                if (!_visible || !_collapsed) return;
                _bubbleRect = targetBubble;
                _currentRect = targetCard;
                ApplyRect(targetCard);
                PositionBubbleOverlay();
                ApplyBubbleShape();
                SaveBubbleDock();
            });
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SnapBubbleToNearestEdge", ex);
        }
    }

    // ── 失焦自动收起 ──────────────────────────────────────────────────────

    private void BeginFocusWatch()
    {
        try
        {
            _foregroundAtExpand = GetForegroundWindow();
            _hadFocus = IsUsbWindowHandle(_foregroundAtExpand);
            _focusTimer.Start();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:BeginFocusWatch", ex);
        }
    }

    private void StopFocusWatch()
    {
        try { _focusTimer.Stop(); } catch { }
    }

    private void OnFocusTick()
    {
        try
        {
            if (!_visible || _collapsed)
            {
                StopFocusWatch();
                return;
            }

            if (_animating) return;

            var fg = GetForegroundWindow();
            if (IsUsbWindowHandle(fg))
            {
                _hadFocus = true;
                return;
            }

            // 本窗口拿到过前台后离开，或前台从插入时的窗口换到了别的窗口 → 收起
            if (_hadFocus || (fg != _foregroundAtExpand && fg != IntPtr.Zero))
            {
                CollapseAll();
                return;
            }

            // 插入时自动展开、还没被激活过：点的是原本就在前台的窗口时前景不变，只能靠鼠标判断
            if (IsMouseButtonDown() && !IsCursorInsideCard())
            {
                CollapseAll();
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:OnFocusTick", ex);
        }
    }

    private bool IsCursorInsideCard()
    {
        if (!GetCursorPos(out var p)) return false;
        var r = _currentRect;
        return p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;
    }

    private static bool IsMouseButtonDown() =>
        (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

    // ── 设备变化 / 弹出 ──────────────────────────────────────────────────

    private void OnEjectSettled()
    {
        if (!_visible) return;
        CloseSelf();
    }

    private void CancelCollapseTimer()
    {
        try { _collapseTimer.Stop(); } catch { }
    }

    // ── 动画 ──────────────────────────────────────────────────────────────

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

    private static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    private static RectInt32 LerpRect(RectInt32 a, RectInt32 b, double t) => new(
        (int)Math.Round(a.X + (b.X - a.X) * t),
        (int)Math.Round(a.Y + (b.Y - a.Y) * t),
        (int)Math.Round(a.Width + (b.Width - a.Width) * t),
        (int)Math.Round(a.Height + (b.Height - a.Height) * t));

    private static Point LerpPoint(Point a, Point b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private void SetFlyingIcon(Point centerDip, double fontSize)
    {
        Canvas.SetLeft(FlyingIcon, centerDip.X - FlyingIcon.Width / 2.0);
        Canvas.SetTop(FlyingIcon, centerDip.Y - FlyingIcon.Height / 2.0);
        FlyingGlyph.FontSize = fontSize;
    }

    /// <summary>逐帧回调（合成器帧时钟驱动，不激活窗口；带看门狗兜住掉帧）。</summary>
    private void Tween(double ms, Func<double, double> ease, Action<double> step, Action? done = null)
    {
        StopSlide();

        var epoch = _slideEpoch;
        var sw = Stopwatch.StartNew();
        _animating = true;

        void Finish()
        {
            if (epoch != _slideEpoch) return;
            StopSlide();
            _animating = false;
            done?.Invoke();
        }

        EventHandler<object> onFrame = (_, _) =>
        {
            if (epoch != _slideEpoch) return;

            var t = Math.Clamp(sw.Elapsed.TotalMilliseconds / ms, 0, 1);
            step(ease(t));

            if (t < 1) return;
            Finish();
        };

        _slideFrame = onFrame;
        CompositionTarget.Rendering += onFrame;

        var watchdog = DispatcherQueue.CreateTimer();
        watchdog.Interval = TimeSpan.FromMilliseconds(ms + 400);
        watchdog.IsRepeating = false;
        watchdog.Tick += (_, _) =>
        {
            if (epoch != _slideEpoch) return;
            step(ease(1));
            Finish();
        };
        _slideWatchdog = watchdog;
        watchdog.Start();
    }

    private void StopSlide()
    {
        _slideEpoch++;

        if (_slideFrame is not null)
        {
            try { CompositionTarget.Rendering -= _slideFrame; }
            catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:StopSlide", ex); }
            _slideFrame = null;
        }

        try
        {
            _slideWatchdog?.Stop();
        }
        catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:StopSlide", ex); }
        _slideWatchdog = null;
    }

    private void CancelScan()
    {
        try { _scanCts?.Cancel(); } catch { }
        _scanCts = null;
    }

    /// <summary>
    /// 弹出前让本进程先松手：停掉最近文档扫描，并暂时关闭目录监听句柄（FileSystemWatcher）。
    /// 两者都会持有卷上的目录句柄，导致卷锁失败（FSCTL_LOCK_VOLUME 返回拒绝访问），
    /// 表现为「系统拒绝弹出」且占用列表里查不到人——实际占用者就是本程序自己。
    /// </summary>
    private async Task ReleaseVolumeHandlesAsync()
    {
        CancelScan();
        _recentMonitor?.Suspend();
        var scan = _scanTask;
        if (scan is { IsCompleted: false })
        {
            try { await Task.WhenAny(scan, Task.Delay(600)); } catch { }
        }
    }

    // ── 交互 ──────────────────────────────────────────────────────────────

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (_collapsed) return;
            if (_device is null) CloseSelf(); else CollapseAll();
        }
    }

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        if (_device is null)
        {
            CloseSelf();
            return;
        }
        CollapseAll();
    }

    private void ExpandNow()
    {
        if (!_visible || !_collapsed) return;

        if (_device is null || !DeviceStillPresent(_device))
        {
            // 气泡对应的盘已经不在：关掉这台，再确认是否还有别的 U 盘
            CloseSelf();
            Initialize();
            return;
        }

        // 启动时只挂了气泡（没扫过最近文档）：先切到「正在整理」再展开，避免闪一下空列表；
        // 收起期间 U 盘里有重命名 / 新移入的文件时，展开前补一次静默重扫。
        if (!_loaded) EnsureRecentLoaded();
        else if (_recentDirty) StartLiveRescan();
        ExpandFromTab();
    }

    private void RecentMore_Click(object sender, RoutedEventArgs e)
    {
        _showAll = !_showAll;
        ApplyRecentState();
        UpdateExpandedLayout();
    }

    private void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not UsbFlyoutFileRow row) return;
        var path = row.File.FullPath;

        if (!File.Exists(path))
        {
            ShowStatus(InfoBarSeverity.Error, "无法打开文件", "文件已不存在，可能已被移动或删除。");
            return;
        }

        if (_opening) return;

        try
        {
            var proc = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            AppLog.Info("usb", $"打开最近文档：{path}（{(proc is null ? "已有实例 / 无句柄" : "pid=" + proc.Id)}）");
            BeginOpeningWatch(proc, row.Name);
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "打开最近文档");
            ShowStatus(InfoBarSeverity.Error, "无法打开文件", "系统没有可用于打开该文件的默认程序。");
        }
    }

    /// <summary>
    /// 点了文件之后别急着收卡片：先提示「正在打开」，等目标程序的窗口真正出现再把它抬到最前，
    /// 然后才收成贴边气泡。U 盘上的大文件（比如上百 MB 的课件）冷启动要十几秒，
    /// 立即收卡片会像「点了没反应」，窗口也容易被其它窗口压在后面。
    /// </summary>
    private void BeginOpeningWatch(Process? proc, string name)
    {
        var epoch = ++_openEpoch;
        if (proc is null)
        {
            if (_visible && !_collapsed) CollapseAll();
            return;
        }

        _opening = true;
        try { AllowSetForegroundWindow(proc.Id); } catch { }
        ShowStatus(InfoBarSeverity.Informational, "正在打开", $"{name} 正在打开，请稍候。");

        _ = Task.Run(async () =>
        {
            var hwnd = IntPtr.Zero;
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 15000)
                {
                    try
                    {
                        if (proc.HasExited) break;
                        proc.Refresh();
                        if (proc.MainWindowHandle != IntPtr.Zero)
                        {
                            hwnd = proc.MainWindowHandle;
                            break;
                        }
                    }
                    catch { break; }
                    await Task.Delay(120);
                }
            }
            finally
            {
                try { proc.Dispose(); } catch { }
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (epoch != _openEpoch) return;
                _opening = false;

                if (hwnd != IntPtr.Zero)
                {
                    BringWindowToFront(hwnd);
                    AppLog.Info("usb", $"文件窗口已出现：{name}");
                }
                else
                {
                    AppLog.Warn("usb", $"未等到文件窗口句柄：{name}");
                }

                if (_visible && !_collapsed) CollapseAll();
            });
        });
    }

    private static void BringWindowToFront(IntPtr hwnd)
    {
        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9);   // SW_RESTORE
            else ShowWindow(hwnd, 5);                  // SW_SHOW
            SetForegroundWindow(hwnd);
        }
        catch { }
    }

    private void OpenDrive_Click(object sender, RoutedEventArgs e)
    {
        if (_device is null || _device.Volumes.Count == 0) return;
        var root = _device.Volumes[0].RootPath;

        if (!Directory.Exists(root))
        {
            ShowStatus(InfoBarSeverity.Warning, "无法打开 U 盘", "设备可能已被拔出，重新插入后再试。");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
            if (_visible && !_collapsed) CollapseAll();
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "打开 U 盘");
            ShowStatus(InfoBarSeverity.Error, "无法打开 U 盘", "系统未能打开资源管理器窗口。");
        }
    }

    private async void Eject_Click(object sender, RoutedEventArgs e)
    {
        if (_device is not { } device || _ejectInProgress) return;

        _ejectInProgress = true;
        CancelCollapseTimer();
        EjectButton.IsEnabled = false;
        OpenDriveButton.IsEnabled = false;
        StatusBar.IsOpen = false;
        SetBusy(true);
        RefreshListHeight();
        UpdateExpandedLayout();

        // 先松开本进程自己持有的卷句柄：FileSystemWatcher 与进行中的扫描都会让锁卷失败
        await ReleaseVolumeHandlesAsync();
        if (!_visible || !ReferenceEquals(_device, device)) return;

        UsbEjectResult result;
        try
        {
            result = await Task.Run(() => UsbDeviceService.Eject(device));
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "弹出 U 盘");
            result = new UsbEjectResult
            {
                Status = UsbEjectStatus.Failed,
                Message = "弹出时出现错误。",
                Technical = ex.Message,
            };
        }

        AppLog.Info("usb", $"浮窗弹出「{device.Name}」（{device.LettersText}）：{result.Status}；{result.Message}；{result.Technical}");

        if (!_visible || !ReferenceEquals(_device, device)) return;

        SetBusy(false);

        if (result.Status == UsbEjectStatus.Success)
        {
            ClearDeviceInternal();
            CollapseButton.IsEnabled = false;      // 成功提示期间不让手动收起（等定时器关掉这台窗口）
            OpenDriveButton.IsEnabled = false;
            EjectButton.IsEnabled = false;
            ShowStatus(InfoBarSeverity.Success, "已安全弹出", result.Message);
            _collapseTimer.Interval = TimeSpan.FromMilliseconds(SuccessCollapseMs);
            _collapseTimer.Start();
            return;
        }

        _ejectInProgress = false;
        _recentMonitor?.Resume();
        EjectButton.IsEnabled = true;
        OpenDriveButton.IsEnabled = Directory.Exists(device.Volumes.Count > 0 ? device.Volumes[0].RootPath : "");

        var message = result.Message;
        if (result.Occupants.Count > 0)
        {
            var names = string.Join("、", result.Occupants.Select(o => o.Display).Take(3));
            var more = result.Occupants.Count > 3 ? " 等" : "";
            message += $" 可能正在使用：{names}{more}";
        }
        else if (result.Status == UsbEjectStatus.Occupied)
        {
            message += " 请关闭占用该设备的程序或窗口后重试。";
        }

        ShowStatus(result.Status == UsbEjectStatus.Occupied ? InfoBarSeverity.Warning : InfoBarSeverity.Error,
            "无法弹出", message);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        CollapseAll();
        if (App.MainWindow is { } main)
            main.OpenToolPage(typeof(Pages.UsbToolPage), null);
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
        RefreshListHeight();
        UpdateExpandedLayout();
    }

    // ── Win32 ────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr dest, IntPtr src1, IntPtr src2, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
