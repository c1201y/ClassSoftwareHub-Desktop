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

        
        _startMinimized = Core.NetAudit.Requested
            || Environment.GetCommandLineArgs()
                .Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        
        _startPalette = Environment.GetCommandLineArgs()
            .Any(a => a.Equals("--palette", StringComparison.OrdinalIgnoreCase));

        
        _startWindow = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--window=", StringComparison.OrdinalIgnoreCase))
            ?["--window=".Length..]
            ?.Trim();
        Activated += OnFirstActivated;

        _ = BootAsync();

        
        
        
        
        
        Core.AppLog.Info("startup", "主窗口构造完成");
    }

    public void StartShell()
    {
        if (!_shellPending) return;
        _shellPending = false;
        NativeShell.Init();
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

    public void RestartApp()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            Core.AppLog.Warn("exit", "重启应用失败：取不到自身可执行文件路径");
            return;
        }

        try
        {
            
            var psi = new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 >nul & start \"\" \"{exe}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            Process.Start(psi);
            Core.AppLog.Info("exit", "已安排重启：约 2 秒后拉起新实例");
        }
        catch (Exception ex)
        {
            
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
        catch { Environment.Exit(0); }
        Core.AppLog.Info("exit", "Application.Exit() 已返回（若进程仍在 = 消息循环没退）");

        
        
        new System.Threading.Thread(() =>
        {
            System.Threading.Thread.Sleep(1500);
            Core.AppLog.Info("exit", "1.5 秒后进程仍在 -> 硬退兜底");
            Environment.Exit(0);
        })
        { IsBackground = true, Name = "csh-exit-watchdog" }.Start();
    }

}
