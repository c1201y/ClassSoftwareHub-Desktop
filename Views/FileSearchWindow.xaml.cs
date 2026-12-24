using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 文件快搜窗口（2026-11-28，移植自 Win7 版的 FileSearchWindow，改成 macOS 聚焦式形态）。
///
/// <para>
/// 无标题栏、系统圆角、背景走应用材质。刚唤出时窗口只有一行搜索框；搜出结果后窗口向下撑高露出列表与底栏，
/// 清空关键词再缩回（Nick 2026-11-28 定：「一开始弹出这个窗口，它只有搜索框位于屏幕的正中间….弹出结果了，
/// 然后再把窗口撑高….撑高的过程要有动画」）。窗口顶边固定、只改高度，搜索框在屏幕上不动，
/// 所以顶边按**撑高后的高度**来居中 —— 展开后整块落在屏幕正中，收起时搜索框位于屏幕上部
/// （「居中稍微往上带一点….展开之后….大概也是一个在居中的位置，而不是居中偏下」）。
/// </para>
/// <para>
/// 外框圆角与搜索框一致（16 DIP）：DWM 只肯给 8px，达不到，于是用窗口区域自己裁
/// （<see cref="Core.WindowChrome.SetRoundRegion"/>，本库侧边栏也是这条路），每次改高度都要重设一次。
/// </para>
/// <para>
/// 失焦**不**收起（Nick 2026-11-28 定）：窗口会一直留在屏幕上，收起靠 Esc、
/// 右上角关闭键或热键再次唤出。所以它保持出现在任务栏与 Alt+Tab 里，免得藏到别的窗口后面找不回来。
/// </para>
/// <para>
/// ⚠️ 方法名 <c>Show</c> 是约定：<c>ToolSidebarWindow</c> 打开「独立窗口」类模块时按名字反射调用
/// （见 <c>Data/SidebarModule.WindowType</c>），改名会静默失效。
/// </para>
/// </summary>
public sealed partial class FileSearchWindow : Window
{
    private const int WidthDip = 720;

    /// <summary>
    /// 收起态高度的初值 = 上下留白 10+10 + 默认输入框约 32；
    /// 实际以显示后量到的行高为准（<see cref="AlignCompactHeight"/>），别把这里当精确值。
    /// </summary>
    private const int CompactHeightDip = 52;

    private const int ExpandedHeightDip = 480;

    /// <summary>搜索框圆角半径 = 默认输入框高度的一半。</summary>
    private const int PillRadiusDip = 16;

    /// <summary>
    /// 搜索框到窗口四边的留白（2026-12-05 统一成 10）。
    /// 外框圆角 = 搜索框圆角 + 留白，这样矮形态下窗口与搜索框才是同心圆。
    /// </summary>
    private const int FrameGapDip = 10;

    private const int FrameRadiusDip = PillRadiusDip + FrameGapDip;

    /// <summary>撑高 / 缩回的时长。200ms 够看出动画，又不至于让人等。</summary>
    private const int LayoutAnimationMs = 200;

    /// <summary>唤出时彩色流光的时长：光带横扫 1100ms，之后 450ms 淡出露出主题色边框。</summary>
    private const int FlowSweepMs = 1100;
    private const int FlowFadeMs = 450;

    private static FileSearchWindow? _instance;

    private readonly DispatcherQueueTimer _debounce;

    /// <summary>边框流光用的渐变刷（StartPoint / EndPoint 逐帧移动，才不用每帧重建画刷）。</summary>
    private readonly LinearGradientBrush? _flowBrush;
    private bool _flowRunning;
    private long _flowStartMs;

    private AppWindow? _appWindow;
    private IntPtr _hwnd;
    private CancellationTokenSource? _queryCts;
    private bool _placed;
    private bool _updatingDrives;
    private int _lastResultCount = -1;

    // 窗口尺寸按 DIP 换算成像素存一份，动画每帧直接用它，免得重复量 DPI
    private int _widthPx;
    private int _compactPx;
    private int _expandedPx;
    private int _topPx;
    private int _radiusPx;

    private bool _wantExpanded;
    private bool _animating;
    private int _animFromPx;
    private int _animToPx;
    private long _animStartMs;

    /// <summary>热键 / 侧边栏唤出。已经开着就调到前面，不重复建窗。</summary>
    public static void Show()
    {
        try
        {
            _instance ??= new FileSearchWindow();
            _instance.BringUp();
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "打开文件快搜窗口");
        }
    }

    /// <summary>退出应用时真正销毁（由 MainWindow 的退出链路调用；没开过就什么都不做）。</summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:111", __ex); }
    }

    private FileSearchWindow()
    {
        InitializeComponent();
        Configure();

        // 唤出时的彩色流光：渐变刷挂到 FlowBorder，逐帧只挪 StartPoint / EndPoint
        _flowBrush = BuildFlowBrush();
        FlowBorder.BorderBrush = _flowBrush;

        // ⚠️ 防抖计时器必须存字段：局部变量会被回收，之后再也不会 Tick
        _debounce = DispatcherQueue.CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(180);
        _debounce.IsRepeating = false;
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            _ = RunSearchAsync();
        };

        FileSearchService.Current.Changed += OnIndexChanged;
        FileSearchService.Current.EnsureStarted();

        // 第一次量到真实行高时校准收起高度（排队的回调可能早于首次布局）
        HeaderBar.SizeChanged += (_, _) => AlignCompactHeight();

        Closed += (_, _) =>
        {
            StopLayoutAnimation();
            StopFlow();
            try { FileSearchService.Current.Changed -= OnIndexChanged; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:138", __ex); }
            try { _queryCts?.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:139", __ex); }
            _debounce.Stop();

            if (ReferenceEquals(_instance, this)) _instance = null;
            AppLog.Info("window", "窗口已关闭｜窗口=文件快搜");
        };
    }

    // ── 窗口配置 ─────────────────────────────────────────────────────────

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _hwnd = hwnd;
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "文件快搜";

            if (_appWindow.Presenter is OverlappedPresenter p)
            {
                p.SetBorderAndTitleBar(false, false);
                p.IsResizable = false;
                p.IsMaximizable = false;
                p.IsMinimizable = false;
            }

            ThemeHost.Apply(Root);
            // 2026-12-05 Nick：这个窗口统一云母 —— 亚克力叠在亮壁纸上文字发糊。
            // Win10 没有云母，BackdropHost 内部自动退亚克力，不是这里的分支。
            BackdropHost.Apply(this, Root, "mica");

            // ⚠️ 必须在显示之前调一次，显示之后系统会照主题再刷一遍框架。
            //    rounded:false —— 外框圆角由窗口区域按搜索框的半径来裁（DWM 只给 8px，不够），
            //    两边都设会叠一层锯齿，见 WindowChrome.SetRoundRegion 的注释。
            WindowChrome.RemoveBorder(hwnd, rounded: false, dark: Root.ActualTheme == ElementTheme.Dark);
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "初始化文件快搜窗口");
        }
    }

    /// <summary>首次定位：窗口顶边按撑高后的高度居中，顶边记下来供撑高时锚定。</summary>
    private void Place()
    {
        if (_appWindow is null) return;

        try
        {
            var scale = Scale();
            var work = DisplayArea.Primary.WorkArea;

            _widthPx = Math.Min((int)Math.Round(WidthDip * scale), Math.Max(320, work.Width - 40));
            _compactPx = Math.Min((int)Math.Round(CompactHeightDip * scale), Math.Max(48, work.Height - 80));
            _radiusPx = (int)Math.Round(FrameRadiusDip * scale);

            // 顶边固定、只往下长 ⇒ 顶边按展开态居中，展开后整块落在屏幕正中；收起时搜索框略偏上
            var marginY = (int)Math.Round(24 * scale);
            _expandedPx = Math.Min((int)Math.Round(ExpandedHeightDip * scale),
                                   Math.Max(_compactPx, work.Height - marginY));
            _topPx = work.Y + Math.Max(0, (work.Height - _expandedPx) / 2);

            _appWindow.ResizeClient(new SizeInt32(_widthPx, _compactPx));
            _appWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - _widthPx) / 2),
                _topPx));
            ApplyRoundRegion(_compactPx);
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "定位文件快搜窗口");
        }
    }

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    // ── 显示 / 收起 ──────────────────────────────────────────────────────

    private void BringUp()
    {
        try
        {
            if (!_placed)
            {
                Place();
                _placed = true;
            }

            // 每次唤出都从「只有搜索框」开始；上次留下的关键词照常重搜，搜到再撑高
            SetExpanded(false, immediate: true);

            _appWindow?.Show();
            Activate();
            PlayFlow();

            // 显示之后系统会重刷一次框架，圆角区域补设一遍
            if (_appWindow is not null) ApplyRoundRegion(_appWindow.ClientSize.Height);

            // 收起高度以实测的输入框行高为准（默认 TextBox 高度跟着控件模板走，别写死）
            DispatcherQueue.TryEnqueue(AlignCompactHeight);

            // 内容要等这一刻之后才挂上视觉树，焦点推到下一个消息循环里给
            DispatcherQueue.TryEnqueue(FocusQuery);

            RefreshStatus();
            UpdateSelectionButtons();

            if (!string.IsNullOrWhiteSpace(QueryBox.Text)) _ = RunSearchAsync();
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "显示文件快搜窗口");
        }
    }

    private void FocusQuery()
    {
        try
        {
            QueryBox.Focus(FocusState.Programmatic);
            QueryBox.SelectAll();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:275", __ex); }
    }

    /// <summary>收起高度按搜索框行的实际高度校正一次（上下各 12 的留白由 XAML 决定）。</summary>
    private void AlignCompactHeight()
    {
        if (_animating || _wantExpanded || _appWindow is null) return;

        // ⚠️ 布局还没跑完时 ActualHeight 是 0，别拿它改窗口（会把窗口压成一条线）
        var headerDip = HeaderBar.ActualHeight;
        if (headerDip < 8) return;

        var scaled = (int)Math.Round((headerDip + FrameGapDip * 2) * Scale());
        if (Math.Abs(scaled - _compactPx) <= 1) return;

        _compactPx = scaled;
        ResizeClamped(_compactPx);
    }

    private void Hide()
    {
        FinishLayoutAnimation();
        StopFlow();
        FlowBorder.Opacity = 0;
        FlowBorder.Visibility = Visibility.Collapsed;
        try { _appWindow?.Hide(); }
        catch (Exception ex) { AppLog.Exception("file-search", ex, "收起文件快搜窗口"); }
    }

    // ── 边框流光 ─────────────────────────────────────────────────────────

    /// <summary>四段彩色光带（青 / 粉 / 琥珀 / 紫），中间留透明间隔，滑动时像几道流光掠过边框。</summary>
    private static LinearGradientBrush BuildFlowBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(-1, 0),
            EndPoint = new Windows.Foundation.Point(0, 0),
        };

        void Stop(double offset, byte alpha, byte r, byte g, byte b) =>
            brush.GradientStops.Add(new GradientStop
            {
                Offset = offset,
                Color = Windows.UI.Color.FromArgb(alpha, r, g, b),
            });

        const byte Full = 255;
        Stop(0.00, 0, 0x34, 0xE0, 0xFF);
        Stop(0.08, Full, 0x34, 0xE0, 0xFF);
        Stop(0.16, 0, 0x34, 0xE0, 0xFF);
        Stop(0.28, 0, 0xFF, 0x6B, 0xD6);
        Stop(0.36, Full, 0xFF, 0x6B, 0xD6);
        Stop(0.44, 0, 0xFF, 0x6B, 0xD6);
        Stop(0.56, 0, 0xFF, 0xCF, 0x5C);
        Stop(0.64, Full, 0xFF, 0xCF, 0x5C);
        Stop(0.72, 0, 0xFF, 0xCF, 0x5C);
        Stop(0.84, 0, 0x8E, 0x7C, 0xFF);
        Stop(0.92, Full, 0x8E, 0x7C, 0xFF);
        Stop(1.00, 0, 0x8E, 0x7C, 0xFF);
        return brush;
    }

    /// <summary>每次唤出都从左边扫一遍彩色流光，扫完淡出露出常驻的主题色边框。</summary>
    private void PlayFlow()
    {
        if (_flowBrush is null) return;

        _flowStartMs = Environment.TickCount64;
        FlowBorder.Visibility = Visibility.Visible;
        FlowBorder.Opacity = 1;
        UpdateFlowBrush(0);

        if (_flowRunning) return;
        _flowRunning = true;
        CompositionTarget.Rendering += OnFlowFrame;
    }

    private void StopFlow()
    {
        if (!_flowRunning) return;
        _flowRunning = false;
        try { CompositionTarget.Rendering -= OnFlowFrame; }
        catch (Exception ex) { AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:StopFlow", ex); }
    }

    private void OnFlowFrame(object? sender, object e)
    {
        if (_flowBrush is null) { StopFlow(); return; }

        var elapsed = Environment.TickCount64 - _flowStartMs;
        if (elapsed >= FlowSweepMs + FlowFadeMs)
        {
            StopFlow();
            FlowBorder.Opacity = 0;
            FlowBorder.Visibility = Visibility.Collapsed;
            return;
        }

        UpdateFlowBrush(Math.Clamp(elapsed / (double)FlowSweepMs, 0, 1));
        if (elapsed > FlowSweepMs)
            FlowBorder.Opacity = Math.Max(0, 1 - (elapsed - FlowSweepMs) / (double)FlowFadeMs);
    }

    private void UpdateFlowBrush(double progress)
    {
        if (_flowBrush is null) return;

        // 渐变带从左侧外滑到右侧外，整条光带横掠窗口边框
        var center = -0.5 + 2.0 * progress;
        _flowBrush.StartPoint = new Windows.Foundation.Point(center - 0.5, 0);
        _flowBrush.EndPoint = new Windows.Foundation.Point(center + 0.5, 0);
    }

    // ── 撑高 / 缩回 ──────────────────────────────────────────────────────

    /// <summary>
    /// 切换「只有搜索框」与「带结果」两种形态。窗口顶边不动，只动高度；
    /// 撑高时先摆出结果区再长高，缩回时等内容区缩没了再藏，避免中途露一块空白。
    /// </summary>
    private void SetExpanded(bool expand, bool immediate = false)
    {
        if (_appWindow is null || _widthPx <= 0) return;

        _wantExpanded = expand;
        if (expand)
        {
            BodyHost.Visibility = Visibility.Visible;
            FooterBar.Visibility = Visibility.Visible;
        }

        var target = expand ? _expandedPx : _compactPx;

        if (immediate)
        {
            StopLayoutAnimation();
            ResizeClamped(target);
            if (!expand) HideContent();
            return;
        }

        if (!_animating && _appWindow.ClientSize.Height == target)
        {
            if (!expand) HideContent();
            return;
        }

        _animFromPx = _appWindow.ClientSize.Height;
        _animToPx = target;
        _animStartMs = Environment.TickCount64;

        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += OnLayoutFrame;
        }
    }

    private void OnLayoutFrame(object? sender, object e)
    {
        if (_appWindow is null)
        {
            StopLayoutAnimation();
            return;
        }

        var t = Math.Clamp((Environment.TickCount64 - _animStartMs) / (double)LayoutAnimationMs, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);                     // ease-out：起手快、收尾稳
        var height = _animFromPx + (int)Math.Round((_animToPx - _animFromPx) * eased);

        ResizeClamped(height);

        if (t < 1) return;
        StopLayoutAnimation();
        if (!_wantExpanded) HideContent();
    }

    private void FinishLayoutAnimation()
    {
        if (!_animating) return;
        StopLayoutAnimation();
        ResizeClamped(_wantExpanded ? _expandedPx : _compactPx);
        if (!_wantExpanded) HideContent();
    }

    private void StopLayoutAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnLayoutFrame;
    }

    private void ResizeClamped(int heightPx)
    {
        try { _appWindow?.ResizeClient(new SizeInt32(_widthPx, heightPx)); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:382", __ex); }
        ApplyRoundRegion(heightPx);
    }

    /// <summary>窗口尺寸一变就重设圆角区域（区域按当时尺寸裁，不重设会露直角）。</summary>
    private void ApplyRoundRegion(int heightPx)
    {
        if (_hwnd == IntPtr.Zero || _radiusPx <= 0) return;
        WindowChrome.SetRoundRegion(_hwnd, _widthPx, heightPx, _radiusPx);
    }

    private void HideContent()
    {
        BodyHost.Visibility = Visibility.Collapsed;
        FooterBar.Visibility = Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Hide();
        }
    }

    // ── 搜索 ────────────────────────────────────────────────────────────

    private void OnIndexChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnIndexChanged);
            return;
        }

        RefreshStatus();

        // 索引刚建好且用户已经输入了关键词 → 用新索引再搜一次
        if (!string.IsNullOrWhiteSpace(QueryBox.Text) && !FileSearchService.Current.IsBusy)
            _ = RunSearchAsync();
    }

    private void Query_TextChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private async Task RunSearchAsync()
    {
        var query = QueryBox.Text ?? "";

        try { _queryCts?.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("FileSearchWindow", "Views/FileSearchWindow.xaml.cs:437", __ex); }
        var cts = new CancellationTokenSource();
        _queryCts = cts;

        if (string.IsNullOrWhiteSpace(query))
        {
            ResultList.ItemsSource = Array.Empty<FileSearchItem>();
            _lastResultCount = 0;
            EmptyHint.Visibility = Visibility.Visible;
            EmptyHint.Text = "输入文件名或路径片段开始搜索，多个关键词用空格分开";
            RefreshStatus();
            UpdateSelectionButtons();
            SetExpanded(false);
            return;
        }

        try
        {
            var results = await FileSearchService.Current.SearchAsync(query, FileSearchService.MaxResults, cts.Token);
            if (cts.IsCancellationRequested) return;

            ResultList.ItemsSource = results;
            _lastResultCount = results.Count;
            EmptyHint.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Text = FileSearchService.Current.Count == 0
                ? "索引还没建立好，稍等几秒再试"
                : "没有找到匹配的文件，换个关键词试试";

            if (results.Count > 0) ResultList.SelectedIndex = 0;
            RefreshStatus();
            UpdateSelectionButtons();

            // 有了结果（或“没找到”这类反馈）才撑高；零结果也撑，否则用户看不到任何回应
            SetExpanded(true);
        }
        catch (OperationCanceledException)
        {
            // 输入又变了，这次查询作废
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "执行文件搜索");
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        var svc = FileSearchService.Current;
        Busy.IsActive = svc.IsBusy;

        var status = svc.StatusText;
        if (_lastResultCount >= 0 && !string.IsNullOrWhiteSpace(QueryBox.Text))
            status = $"结果 {_lastResultCount} 条 · " + status;

        StatusText.Text = status;
        ToolTipService.SetToolTip(StatusText, status);
    }

    private void UpdateSelectionButtons()
    {
        var has = ResultList.SelectedItem is FileSearchItem;
        OpenButton.IsEnabled = has;
        RevealButton.IsEnabled = has;
        CopyButton.IsEnabled = has;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionButtons();

    private void Query_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Enter:
                e.Handled = true;
                OpenSelected();
                break;

            case Windows.System.VirtualKey.Down:
                e.Handled = true;
                if (ResultList.Items.Count > 0)
                {
                    if (ResultList.SelectedIndex < 0) ResultList.SelectedIndex = 0;
                    ResultList.Focus(FocusState.Programmatic);
                }
                break;
        }
    }

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Up && ResultList.SelectedIndex <= 0)
        {
            e.Handled = true;
            QueryBox.Focus(FocusState.Programmatic);
        }
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ResultList.SelectedItem is FileSearchItem) OpenSelected();
    }

    // ── 结果操作 ─────────────────────────────────────────────────────────

    private FileSearchItem? Selected => ResultList.SelectedItem as FileSearchItem;

    private void Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        var item = Selected
                   ?? (ResultList.Items.Count > 0 ? ResultList.Items[0] as FileSearchItem : null);
        if (item is null) return;

        if (!FileSearchService.TryOpen(item))
            StatusText.Text = "打不开：" + item.Path;
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (FileSearchService.TryReveal(Selected)) return;
        StatusText.Text = "定位失败：" + (Selected?.Path ?? "");
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item is null) return;

        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(item.Path);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            StatusText.Text = "路径已复制";
        }
        catch (Exception ex)
        {
            AppLog.Exception("file-search", ex, "复制结果路径");
        }
    }

    // ── 索引范围 ─────────────────────────────────────────────────────────

    private void IndexFlyout_Opening(object sender, object e)
    {
        _updatingDrives = true;
        IndexPanel.Children.Clear();

        var drives = FileSearchService.AvailableDrives();
        var wanted = App.Settings.Current.FileSearchDrives ?? Array.Empty<string>();

        IndexPanel.Children.Add(new TextBlock { Text = "索引范围", FontSize = 12, Opacity = 0.65 });

        if (drives.Count == 0)
        {
            IndexPanel.Children.Add(new TextBlock
            {
                Text = "没有可索引的磁盘",
                FontSize = 12.5,
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        foreach (var drive in drives)
        {
            var box = new CheckBox
            {
                Content = drive + "\\",
                MinWidth = 0,
                Tag = drive,
                IsChecked = wanted.Length == 0
                            || wanted.Any(w => w.TrimEnd('\\').Equals(drive, StringComparison.OrdinalIgnoreCase)),
            };

            box.Checked += Drive_Toggled;
            box.Unchecked += Drive_Toggled;
            IndexPanel.Children.Add(box);
        }

        IndexPanel.Children.Add(new TextBlock
        {
            Text = "全部勾选时跟随本机磁盘变化；只勾选部分磁盘后重建会清掉缓存。",
            FontSize = 11.5,
            Opacity = 0.55,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 240,
        });

        var rebuild = new Button
        {
            Content = "重建索引",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 6, 0, 0),
        };
        rebuild.Click += (_, _) =>
        {
            FileSearchService.Current.Rebuild();
            RefreshStatus();
        };
        IndexPanel.Children.Add(rebuild);

        _updatingDrives = false;
    }

    private void Drive_Toggled(object sender, RoutedEventArgs e)
    {
        if (_updatingDrives) return;

        var boxes = IndexPanel.Children.OfType<CheckBox>().ToList();
        var chosen = boxes.Where(b => b.IsChecked == true)
                          .Select(b => (string)b.Tag)
                          .ToList();

        // 全不选等于“无从索引”，把刚取消的那颗勾回去
        if (chosen.Count == 0)
        {
            _updatingDrives = true;
            if (sender is CheckBox box) box.IsChecked = true;
            _updatingDrives = false;
            StatusText.Text = "至少保留一个磁盘";
            return;
        }

        App.Settings.Current.FileSearchDrives =
            chosen.Count == boxes.Count ? Array.Empty<string>() : chosen.ToArray();
        App.Settings.Save();

        FileSearchService.Current.RebuildForScopeChange();
        RefreshStatus();
    }
}
