using System.ComponentModel;
using System.Diagnostics;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;
using WinRT;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop;

public sealed partial class MainWindow : Window
{

    private readonly SettingsStore _settings = App.Settings;

    private readonly WebViewRuntimeService _runtime = App.WebRuntime;

    private AppWindow? _appWindow;

    private bool _firstActivated;

    private readonly bool _startMinimized;

    private readonly bool _startPalette;

    private readonly string? _startWindow;

    private bool _shellPending;

    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();

        Title = ShellConfig.WindowTitle;

        ConfigureWindow();
        ConfigureTitleBar();
        ApplyTheme(_settings.Current.Theme);
        ApplyBackdrop(_settings.Current.Backdrop);

        Closed += OnWindowClosed;

        
        InitTray();

        
        
        Services.License.ClientAuth.ActivationRequired += OnActivationRequired;

        
        DownloadManager.Current.Finished += OnDownloadFinished;

        
        
        
        App.Content.Load();

        
        
        
        if (App.ShellDeferredForOobe)
        {
            _shellPending = true;
        }
        else
        {
            NativeShell.Init();
        }

        NativeShell.SetIcon(LoadAppIcon());
        SetTitleBar(NativeShell.TitleBarElement);

        
        _ = SyncContentAsync();

        
        // 自动更新后的托盘重启（App.OnLaunched 在构造本窗口前已消费标记）同样收进托盘，
        // 否则首帧后窗口自己露出来、更新日志也会跟着弹（2026-12-27 补）。
        _startMinimized = App.RelaunchedToTray
            || Core.NetAudit.Requested
            || Environment.GetCommandLineArgs()
                .Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        
        _startPalette = Environment.GetCommandLineArgs()
            .Any(a => a.Equals("--palette", StringComparison.OrdinalIgnoreCase));

        
        _startWindow = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--window=", StringComparison.OrdinalIgnoreCase))
            ?["--window=".Length..]
            ?.Trim();
        Activated += OnFirstActivated;

        // 独立启动画面：主窗口在背后静默预加载，首屏就绪后再显示（2026-12-26 二改）
        HookLaunchCompletion();

        _ = BootAsync();

        
        
        
        
        
        Core.AppLog.Info("startup", "主窗口构造完成");
    }

    public void StartShell()
    {
        if (!_shellPending) return;
        _shellPending = false;
        NativeShell.Init();
    }

    // ── 独立启动画面与主窗口的交接（2026-12-26 二改）─────────────────────────
    // 启动画面由 Services.LaunchSplash 在 Program.Main 最早期单独建窗显示；
    // 本窗口此时不 Activate，在背后完成 Shell / 首页 / 横幅加载，
    // 等 App.FirstScreenReady（或首屏 Loaded 兜底）再撤启动画面、亮出已就绪的主窗口。
    // 不等联网软件清单，离线打开不会卡住；6 秒硬上限防止加载异常时主窗口一直不出现。

    private bool _launchDismissed;

    private void HookLaunchCompletion()
    {
        if (!LaunchSplash.IsShowing) return;

        App.FirstScreenReady += OnFirstScreenReady;
        HookLaunchFallback();
        _ = Task.Delay(6000).ContinueWith(_ => DispatcherQueue.TryEnqueue(DismissLaunchSplash));
    }

    private void HookLaunchFallback()
    {
        void ScheduleFallback()
        {
            _ = Task.Delay(900).ContinueWith(_ => DispatcherQueue.TryEnqueue(DismissLaunchSplash));
        }

        var frame = NativeShell.ShellContentFrame;
        if (frame.Content is FrameworkElement current)
        {
            if (current.IsLoaded) ScheduleFallback();
            else current.Loaded += (_, _) => ScheduleFallback();
            return;
        }

        void OnNavigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            frame.Navigated -= OnNavigated;
            if (e.Content is FrameworkElement element && !element.IsLoaded)
                element.Loaded += (_, _) => ScheduleFallback();
            else
                ScheduleFallback();
        }
        frame.Navigated += OnNavigated;
    }

    private void OnFirstScreenReady() => DispatcherQueue.TryEnqueue(DismissLaunchSplash);

    private void DismissLaunchSplash()
    {
        if (_launchDismissed) return;
        _launchDismissed = true;
        App.FirstScreenReady -= OnFirstScreenReady;

        LaunchSplash.Dismiss();
        LaunchSplash.Diag("主窗口首屏就绪，交接完成");

        if (!App.ActivateOnSplashDismiss) return;
        try
        {
            Activate();
            if (App.FlushChangelogOnSplashDismiss)
                FlushPendingChangelogNow();
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("startup", "启动画面结束后显示主窗口失败：" + ex.Message);
        }
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_firstActivated) return;
        _firstActivated = true;
        Activated -= OnFirstActivated;
        Core.NetAudit.Mark("首屏后");

        
        
        ApplyWindowRounding();

        
        
        StartToolSidebarAfterFirstFrame();

        if (_startPalette)
        {
            
            HideToTray();
            Views.ToolPaletteWindow.ShowTool();
        }
        else if (_startMinimized)
        {
            
            HideToTray();
        }

        
        if (_startWindow is { Length: > 0 } windowId) ShowSidebarWindowById(windowId);

        
        _ = CheckUpdateOnStartupAsync();

        
        
        
        
        _ = Services.LegalTextSource.RefreshAsync();

        
        
        var startupLink = App.TakeStartupLink();
        if (startupLink is { Length: > 0 }) _ = HandleAppUriAsync(startupLink);

        
        
    }

    /// <summary>
    /// 隐藏启动（开机自启 --minimized、自动更新后的托盘重启、--palette 等）：
    /// 主窗口不 Activate（2026-12-27 起），不会走 <see cref="OnFirstActivated"/>；
    /// 这里把首次启动该做的事补完，否则侧边栏要等用户手动点开主界面才出来（2026-12-29 修）。
    /// 更新日志不在此时弹，等用户从托盘唤回主界面时由 <see cref="ShowFromTray"/> 补弹。
    /// </summary>
    public void BeginHiddenStartup()
    {
        if (_firstActivated) return;
        _firstActivated = true;
        Activated -= OnFirstActivated;

        try
        {
            Core.NetAudit.Mark("首屏后");
            ApplyWindowRounding();

            // 没有主窗口首帧可等：直接撤启动画面、挂侧边栏
            LaunchSplash.Dismiss();
            StartToolSidebar();
            _ = PrewarmWebRuntimeAsync();

            if (_startPalette) Views.ToolPaletteWindow.ShowTool();
            if (_startWindow is { Length: > 0 } windowId) ShowSidebarWindowById(windowId);

            _ = CheckUpdateOnStartupAsync();
            _ = Services.LegalTextSource.RefreshAsync();

            var startupLink = App.TakeStartupLink();
            if (startupLink is { Length: > 0 }) _ = HandleAppUriAsync(startupLink);
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("startup", "隐藏启动初始化失败：" + ex.Message);
        }
    }

    private static void ShowSidebarWindowById(string id)
    {
        try
        {
            var type = Data.SidebarModules.Find(id)?.WindowType;
            if (type is null)
            {
                Core.AppLog.Warn("startup", $"--window={id} 没有对应的浮窗模块，忽略");
                return;
            }

            if (!Data.SidebarWindowLauncher.TryShow(type))
            {
                Core.AppLog.Warn("startup", $"--window={id}：{type.Name} 没有可调用的 public static Show()");
                return;
            }

            Core.AppLog.Step("startup", $"--window={id} 已打开 {type.Name}");
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("startup", $"--window={id} 打开失败：" + ex.Message);
        }
    }

    private void StartToolSidebar()
    {
        try
        {
            Views.ToolSidebarWindow.ApplySetting();
            Services.Overlay.OverlayEntries.SyncAll();
            Core.AppLog.Info("startup", "工具侧边栏已挂出");
        }
        catch (Exception ex)
        {
            
            Core.AppLog.Info("startup", "工具侧边栏挂出失败: " + ex.Message);
        }
    }

    private static async System.Threading.Tasks.Task PrewarmWebRuntimeAsync()
    {
        try
        {
            if (!WebViewRuntimeService.IsRuntimeInstalled()) return;

            await App.WebRuntime.GetEnvironmentAsync();
            Core.AppLog.Step("startup", "WebView2 环境已预热");
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("startup", ex, "预热 WebView2");
        }
    }

    // 首帧等待：渲染回调与看门狗计时器都存字段，触发后或窗口关闭时成对摘掉（2026-12-19，清单 03）。
    private EventHandler<object>? _firstFrameHandler;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _firstFrameGuardTimer;
    private bool _firstFrameDone;

    private void StartToolSidebarAfterFirstFrame()
    {
        _firstFrameDone = false;
        var queue = DispatcherQueue;

        void Fire(string how)
        {
            if (_firstFrameDone) return;
            _firstFrameDone = true;

            ReleaseFirstFrameHooks();

            Core.AppLog.Info("startup", $"主窗口首帧就绪（{how}）→ 挂工具侧边栏");
            // 独立启动画面在首帧真正渲染完成时撤出，随后亮出已加载好的主窗口
            DispatcherQueue?.TryEnqueue(DismissLaunchSplash);
            StartToolSidebar();

            
            
            
            _ = PrewarmWebRuntimeAsync();
        }

        _firstFrameHandler = (_, _) => Fire("首帧");
        try
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += _firstFrameHandler;
        }
        catch
        {
            Fire("帧回调挂不上");       
            return;
        }

        try
        {
            if (queue is not null)
            {
                _firstFrameGuardTimer = queue.CreateTimer();
                _firstFrameGuardTimer.Interval = TimeSpan.FromMilliseconds(2000);
                _firstFrameGuardTimer.IsRepeating = false;
                _firstFrameGuardTimer.Tick += (_, _) => Fire("超时兜底");
                _firstFrameGuardTimer.Start();
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:273", __ex); }
    }

    /// <summary>摘掉首帧等待的渲染回调与看门狗（可重复调用）。</summary>
    private void ReleaseFirstFrameHooks()
    {
        if (_firstFrameHandler is not null)
        {
            try { Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _firstFrameHandler; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:281", __ex); }
            _firstFrameHandler = null;
        }
        if (_firstFrameGuardTimer is not null)
        {
            try { _firstFrameGuardTimer.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:286", __ex); }
            _firstFrameGuardTimer = null;
        }
    }

    public bool IsVisibleNow()
    {
        try { return IsWindowVisible(WindowNative.GetWindowHandle(this)); }
        catch { return false; }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _visibleWatchdogTimer;

    public void ArmStartupVisibleWatchdog()
    {
        try
        {
            try { _visibleWatchdogTimer?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:303", __ex); }
            var timer = DispatcherQueue.CreateTimer();
            _visibleWatchdogTimer = timer;
            timer.Interval = TimeSpan.FromMilliseconds(800);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                try
                {
                    if (IsVisibleNow()) return;

                    Core.AppLog.Info("startup", "主窗口 Activate 之后仍不可见，强制再显示一次");
                    ShowFromTray();
                    Core.AppLog.Info("startup", "可见性兜底执行完毕，当前可见=" + IsVisibleNow());
                }
                catch (Exception ex)
                {
                    Core.AppLog.Info("startup", "可见性兜底执行失败: " + ex.Message);
                }
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("startup", "可见性兜底装不上: " + ex.Message);
        }
    }

    private async Task SyncContentAsync()
    {
        App.Content.SetSyncing(true);
        try
        {
            var before = App.Content.SourceKind;
            var result = await Services.ContentUpdater.SyncAsync();

            if (!result.Updated && before == "cache") return;

            
            var oldSource = App.Content.Source;
            var oldCount = App.Content.Apps.Count;
            App.Content.Load();

            var changed = App.Content.Source != oldSource || App.Content.Apps.Count != oldCount;
            if (changed)
                Core.AppLog.Info("content", $"{result.Message}；{oldSource} → {App.Content.Source}");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:350", __ex); }
        finally
        {
            App.Content.SetSyncing(false);
        }
    }

    private SubmitWindow? _submitWindow;

    public SubmitWindow? SubmitWindowRef => _submitWindow;

    public Pages.ShellPage Shell => NativeShell;

    public async void OpenSubmitWindow()
    {
        if (_submitWindow is not null)
        {
            _submitWindow.Activate();
            return;
        }

        
        if (!_runtime.Probe())
        {
            await ShowRuntimeMissingDialogAsync(ShellConfig.SubmitPageUrl);
            return;
        }

        _submitWindow = new SubmitWindow();
        _submitWindow.Closed += (_, _) => _submitWindow = null;
        _submitWindow.Activate();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Core.AppLog.Info("exit", $"主窗口 Closed (exitRequested={_exitRequested})");
        DownloadManager.Current.Finished -= OnDownloadFinished;
        Services.License.ClientAuth.ActivationRequired -= OnActivationRequired;
        Activated -= OnFirstActivated;
        ReleaseFirstFrameHooks();
        try { _visibleWatchdogTimer?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:393", __ex); }
        _visibleWatchdogTimer = null;
        try { _boundsTimer?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:395", __ex); }
        _boundsTimer = null;
        try { _placementSettleTimer?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:397", __ex); }
        _placementSettleTimer = null;
        try { _settings.Save(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:399", __ex); }
        try { _tray?.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:400", __ex); }
        _tray = null;
        try { _trayTools?.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:402", __ex); }
        _trayTools = null;

        
        
        
        
        
        
        if (!_exitRequested)
        {
            _exitRequested = true;
            App.IsExiting = true;
            FinishExit();
        }
    }

    private Task BootAsync()
    {
        
        
        _runtime.Probe();
        RuntimePanel.Visibility = Visibility.Collapsed;

        
        Services.VersionHistory.Record();
        return Task.CompletedTask;
    }

    private void HandleMissingRuntime()
    {
        var choice = _settings.Current.WebView2MissingChoice;
        if (choice == "browser")
        {
            OpenExternal(ShellConfig.SiteUrl);
            ExitApp();
            return;
        }

        if (choice == "install")
            OpenExternal(ShellConfig.WebView2DownloadUrl);

        RuntimePanel.Visibility = Visibility.Visible;
        if (NoPromptCheck is not null && choice.Length > 0)
            NoPromptCheck.IsChecked = true;
    }

    private void InstallRuntime_Click(object sender, RoutedEventArgs e)
    {
        if (NoPromptCheck?.IsChecked == true) _settings.Current.WebView2MissingChoice = "install";
        _settings.Save();
        OpenExternal(ShellConfig.WebView2DownloadUrl);
    }

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (NoPromptCheck?.IsChecked == true) _settings.Current.WebView2MissingChoice = "browser";
        _settings.Save();
        OpenExternal(ShellConfig.SiteUrl);
        ExitApp();
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e) => ExitApp();

    public void OpenToolSettings(Type pageType)
    {
        try
        {
            ShowFromTray();
            Shell.NavigateToTool(pageType);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("palette", ex, "打开工具设置页");
        }
    }

    /// <summary>打开某个工具页并把数据交给它（右键菜单「清理幽灵文件」要带目录进来）。</summary>
    public void OpenToolPage(Type pageType, object? parameter)
    {
        try
        {
            ShowFromTray();
            Shell.NavigateToTool(pageType, parameter);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("shell", ex, "打开工具页并传参");
        }
    }

    /// <summary>打开应用主界面的「关于」页（常用工具窗口 Rail 底部关于按钮的入口）。</summary>
    public void OpenAbout()
    {
        try
        {
            ShowFromTray();
            Shell.NavigateTo("about");
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("shell", ex, "打开关于页");
        }
    }

    public void RestartApp()
    {
        // 托盘命令可能来自托盘的独立消息线程：收拢到 UI 线程再走，
        // 这样释放单实例互斥量（必须由当初 WaitOne 的线程释放）才不会失败。
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(RestartApp);
            return;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            Core.AppLog.Warn("exit", "重启应用失败：取不到自身可执行文件路径");
            return;
        }

        try
        {
            // 按 AGENTS.md §10.1：交给常驻外壳 explorer.exe 拉起新实例，父进程是 explorer，
            // 旧实例退出/收尾时带不走新实例。
            // 拉起前先交出单实例互斥量：不然新实例会赶在旧实例退完前启动，
            // 被判定成「已有实例」唤醒旧进程后自己退出，表现成重启无声失败。
            App.ReleaseInstanceLock();

            var psi = new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"\"{exe}\"",
                UseShellExecute = false,
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? "",
            };
            Process.Start(psi);
            Core.AppLog.Info("exit", "已通过 explorer 安排重启新实例");
        }
        catch (Exception ex)
        {
            // 没安排成功就别退：把单实例锁收回来继续用当前实例。
            try
            {
                var mutex = new Mutex(initiallyOwned: false, Core.ShellConfig.MutexName, out _);
                try { mutex.WaitOne(0, false); } catch (AbandonedMutexException) { }
            }
            catch { }
            Core.AppLog.Fail("exit", ex, "安排重启失败，本次不退出");
            return;
        }

        ExitApp();
    }

    public async System.Threading.Tasks.Task HandleAppUriAsync(string uri)
    {
        try
        {
            var target = Core.AppUri.Parse(uri);
            if (target is null)
            {
                
                
                if (uri.StartsWith(Core.AppUri.SystemSchemePrefix, StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(uri, UriKind.Absolute, out var systemUri))
                {
                    await Windows.System.Launcher.LaunchUriAsync(systemUri);
                }
                else
                {
                    Core.AppLog.Warn("links", "无法识别的链接：" + uri);
                }
                return;
            }

            ShowFromTray();
            Core.AppLog.Step("links", $"处理链接 {target.Kind}/{target.Target}");

            switch (target.Kind)
            {
                case Core.AppUriKind.Settings:
                    Shell?.NavigateToSettings(target.Target);
                    break;

                case Core.AppUriKind.Page:
                case Core.AppUriKind.Tool:
                    
                    
                    Shell?.NavigateTo(target.Target);
                    break;

                case Core.AppUriKind.Article:
                    
                    Shell?.NavigateToDocArticle(target.Target);
                    break;

                case Core.AppUriKind.System:
                    if (Uri.TryCreate(target.Raw, UriKind.Absolute, out var sys))
                        await Windows.System.Launcher.LaunchUriAsync(sys);
                    break;
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("links", ex, "处理应用链接");
        }
    }

    public void ExitApp()
    {
        Core.AppLog.Info("exit", "ExitApp() 被调用");
        _exitRequested = true;
        
        
        
        
        
        App.IsExiting = true;
        
        
        SaveWindowState(flush: true);
        try { _settings.Save(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:592", __ex); }
        try { _tray?.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:593", __ex); }
        _tray = null;
        try { _trayTools?.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:595", __ex); }
        _trayTools = null;
        FinishExit();
    }

    private void FinishExit()
    {
        
        
        
        

        
        
        
        
        
        
        try { _hotkeys?.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:613", __ex); }   
        Core.AppLog.Info("exit", "开始显式关闭所有窗口");
        try { Views.ToolPaletteWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:615", __ex); }
        try { Views.QqFeedbackGuideWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:616", __ex); }
        try { Views.ToolSidebarWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:617", __ex); }
        try { Services.Overlay.OverlayEntries.CloseAllForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:618", __ex); }
        try { Services.LocalProxy.LocalProxyService.Shutdown(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:618", __ex); }
        try { Views.LogDetailWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:618", __ex); }
        try { Views.LegalWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:619", __ex); }
        try { Views.ChangelogWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:620", __ex); }
        try { Views.VersionSettingsWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:621", __ex); }
        try { Views.AnnounceStickyWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:621", __ex); }
        try { Views.SubjectToolsWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:622", __ex); }
        try { Views.HashCheckWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:623", __ex); }
        try { Views.ImageColorWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:624", __ex); }
        try { Views.QuickLookupWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:625", __ex); }
        try { Views.FileSearchWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:626", __ex); }
        try { Views.FreeViewWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:627", __ex); }
        try { Views.Markdown.MicaEditorWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:629", __ex); }
        try { Views.UsbArrivalFlyoutWindow.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:630", __ex); }
        try { Views.UsbPortReminder.CloseForExit(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:630", __ex); }
        try { Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.xaml.cs:630", __ex); }
        Core.AppLog.Info("exit", "窗口已全部请求关闭");

        try { Application.Current.Exit(); }
        catch { }
        Core.AppLog.Info("exit", "Application.Exit() 已返回，主动结束进程");

        // 先挂硬退兜底，再主动结束进程：
        // ⚠️ 让 WinUI 走完自己的析构链时，Microsoft.UI.Xaml.dll 会在进程收尾阶段
        //    稳定 0xc0000005（崩溃事件日志每次退出/重启都有一条）；同时 ProcessExit /
        //    终结器拖延也会让单实例 Mutex 迟迟不释放，新实例被挡下。这里直接退出最干净。
        new System.Threading.Thread(() =>
        {
            System.Threading.Thread.Sleep(1500);
            Core.AppLog.Info("exit", "1.5 秒后进程仍在 -> 硬退兜底");
            try { Process.GetCurrentProcess().Kill(); } catch { Environment.Exit(0); }
        })
        { IsBackground = true, Name = "csh-exit-watchdog" }.Start();

        Environment.Exit(0);
    }

}
