using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Input;                 
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace ClassSoftwareHub.Desktop;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    
    
    
    
    
    
    
    
    
    
    
    public static bool IsExiting { get; set; }

    public static SettingsStore Settings { get; } = new();
    public static ITelemetryService Telemetry { get; private set; } = new NoopTelemetryService(Settings);

    
    public static Core.ContentStore Content { get; } = new();

    
    
    
    
    
    
    
    public static WebViewRuntimeService WebRuntime { get; } = new();

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    

    private static MenuFlyout? _textEditMenu;
    private static TextBox? _textMenuTarget;
    
    private static FrameworkElement? _contentRoot;

    
    private static bool _rightButtonDown;
    
    private static long _menuOpenedTicks;
    private static Windows.Foundation.Point _menuOpenedAt;

    
    private static FlyoutBase? _openFlyout;
    
    private static readonly HashSet<FlyoutBase> _guardedFlyouts = new();
    
    private static long _suppressReopenUntilTicks;

    
    
    
    
    
    private void SetupTextEditContextMenu()
    {
        try
        {
            var menu = new MenuFlyout();
            menu.Opening += TextEditMenu_Opening;
            menu.Items.Add(MakeTextMenuItem("剪切", "cut", "\uE8C6", "Ctrl+X"));
            menu.Items.Add(MakeTextMenuItem("复制", "copy", "\uE8C8", "Ctrl+C"));
            menu.Items.Add(MakeTextMenuItem("粘贴", "paste", "\uE77F", "Ctrl+V"));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MakeTextMenuItem("全选", "selectall", "\uE8B3", "Ctrl+A"));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MakeTextMenuItem("撤销", "undo", "\uE7A7", "Ctrl+Z"));
            _textEditMenu = menu;

            
            
            
            
            
            
            

            Core.AppLog.Info("ui", "文本框右键菜单：兜底菜单已就绪（正常走系统自带的那个）");
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", $"文本框右键菜单构建失败：{ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
        }
    }

    private MenuFlyoutItem MakeTextMenuItem(string text, string tag, string glyph, string accel)
    {
        var item = new MenuFlyoutItem
        {
            Text = text,
            Tag = tag,
            Icon = new FontIcon { Glyph = glyph },
        };

        
        
        item.KeyboardAcceleratorTextOverride = accel;
        item.Click += TextEditMenu_Click;
        return item;
    }

    private void TextEditMenu_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;

        var tb = flyout.Target as TextBox;
        _textMenuTarget = tb;
        if (tb is null) return;

        var hasSelection = tb.SelectionLength > 0;

        foreach (var item in flyout.Items)
        {
            if (item is not MenuFlyoutItem mi || mi.Tag is not string tag) continue;

            mi.IsEnabled = tag switch
            {
                "cut" => hasSelection && !tb.IsReadOnly,
                "copy" => hasSelection,
                "paste" => !tb.IsReadOnly,
                "selectall" => tb.Text.Length > 0,
                "undo" => tb.CanUndo,
                _ => true,
            };
        }
    }

    private async void TextEditMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem mi || mi.Tag is not string tag) return;
        if (_textMenuTarget is not { } tb) return;

        
        
        
        switch (tag)
        {
            case "cut":
                if (tb.SelectionLength == 0 || tb.IsReadOnly) break;
                CopyToClipboard(tb.SelectedText);
                tb.SelectedText = "";            
                break;

            case "copy":
                if (tb.SelectionLength == 0) break;
                CopyToClipboard(tb.SelectedText);
                break;

            case "paste":
                if (tb.IsReadOnly) break;
                await PasteFromClipboardAsync(tb);
                break;

            case "selectall":
                tb.SelectAll();
                break;

            case "undo":
                tb.Undo();
                break;
        }

        
        tb.Focus(FocusState.Programmatic);
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    private void OnRootRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (_contentRoot is null) return;

        try
        {
            
            if (TryOpenTextMenu(e.GetPosition(_contentRoot), "触摸长按")) e.Handled = true;
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", "文本框右键菜单弹出失败（RightTapped）：" + ex.Message);
        }
    }

    
    
    
    
    
    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_contentRoot is null) return;

        try
        {
            _rightButtonDown = e.GetCurrentPoint(_contentRoot).Properties.IsRightButtonPressed;
        }
        catch
        {
            _rightButtonDown = false;      
        }

        try
        {
            if (_rightButtonDown)
                _suppressReopenUntilTicks = 0;      
            else
                DismissTextMenuBecauseClickAway();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:277", __ex); }
    }

    
    
    
    
    
    
    
    private static void DismissTextMenuBecauseClickAway()
    {
        var flyout = _openFlyout;
        if (flyout is null) return;

        _suppressReopenUntilTicks = Environment.TickCount64 + 600;

        if (!flyout.IsOpen) return;      

        try { flyout.Hide(); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:297", __ex); }
    }

    
    
    
    
    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_rightButtonDown) return;
        _rightButtonDown = false;

        if (_contentRoot is null) return;

        try
        {
            var pt = e.GetCurrentPoint(_contentRoot);
            if (pt.Properties.PointerUpdateKind != PointerUpdateKind.RightButtonReleased) return;

            if (TryOpenTextMenu(pt.Position, "鼠标")) e.Handled = true;   // 已弹菜单就吞掉事件，阻止 RightTapped 再弹一次（#373）
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", "文本框右键菜单弹出失败（指针）：" + ex.Message);
        }
    }

    
    
    
    
    
    
    
    
    
    
    
    private bool TryOpenTextMenu(Windows.Foundation.Point pt, string source)
    {
        if (_contentRoot is null) return false;

        
        var now = Environment.TickCount64;
        if (now - _menuOpenedTicks < 400 &&
            Math.Abs(pt.X - _menuOpenedAt.X) < 8 &&
            Math.Abs(pt.Y - _menuOpenedAt.Y) < 8)
        {
            return false;
        }

        var tb = HitTestTextBox(_contentRoot, pt);
        if (tb is null)
        {
            
            Core.AppLog.Info("ui", $"右键菜单：来源={source} 点={pt.X:F0},{pt.Y:F0} 命中=（无）");
            return false;
        }

        Core.AppLog.Info("ui",
            $"右键菜单：来源={source} 点={pt.X:F0},{pt.Y:F0} 命中={tb.Name} "
            + $"自带菜单={tb.ContextFlyout?.GetType().Name ?? "（null）"}");

        try
        {
            
            var tl = tb.TransformToVisual(_contentRoot).TransformPoint(new Windows.Foundation.Point(0, 0));
            var pos = new Windows.Foundation.Point(pt.X - tl.X, pt.Y - tl.Y);

            
            
            
            
            
            
            
            var native = tb.ContextFlyout;

            // 2026-11-21 #373：TextBox 自带的 ContextFlyout 由系统在右键抬起/长按时自行展开。
            // 这里再手动 ShowAt 一次就会并排出现两个菜单（日志里能同时看到两次「右键菜单：来源=鼠标」）。
            // 自带菜单存在时直接放手交给系统，只给没有自带菜单的控件补兜底菜单。
            if (native is not null)
            {
                Core.AppLog.Info("ui",
                    $"右键菜单：来源={source} 命中={tb.Name} 自带菜单={native.GetType().Name}，交给系统展开");
                return false;
            }

            native = _textEditMenu;
            _textMenuTarget = tb;

            if (native is null) return false;

            _menuOpenedTicks = now;
            _menuOpenedAt = pt;

            AttachFlyoutGuard(native);        

            
            
            
            
            
            var toShow = native;
            if (!_contentRoot.DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        toShow.ShowAt(tb, new FlyoutShowOptions { Position = pos });
                        _openFlyout = toShow;      
                    }
                    catch (Exception ex)
                    {
                        Core.AppLog.Error("ui", "文本框右键菜单弹出失败：" + ex.Message);
                    }
                }))
            {
                Core.AppLog.Warning("ui", "文本框右键菜单：DispatcherQueue 满了，这次没弹");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", "文本框右键菜单弹出失败：" + ex.Message);
            return false;
        }
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    private static void AttachFlyoutGuard(FlyoutBase flyout)
    {
        if (!_guardedFlyouts.Add(flyout)) return;      

        try
        {
            flyout.Opening += (_, _) =>
            {
                
                if (Environment.TickCount64 >= _suppressReopenUntilTicks) return;

                var queue = _contentRoot?.DispatcherQueue;
                if (queue is null) return;

                queue.TryEnqueue(() =>
                {
                    try
                    {
                        if (!flyout.IsOpen) return;
                        flyout.Hide();
                        Core.AppLog.Info("ui", "右键菜单：点别处之后平台又把它弹回来了，已收起");
                    }
                    catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:469", __ex); }
                });
            };

            flyout.Closed += (_, _) =>
            {
                if (ReferenceEquals(_openFlyout, flyout)) _openFlyout = null;
            };
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", "右键菜单：关闭守卫挂载失败：" + ex.Message);
        }
    }

    
    
    
    
    private static TextBox? HitTestTextBox(DependencyObject node, Windows.Foundation.Point pt)
    {
        TextBox? best = null;
        var bestArea = double.MaxValue;

        void Walk(DependencyObject n)
        {
            if (n is TextBox tb && _contentRoot is not null)
            {
                try
                {
                    var tl = tb.TransformToVisual(_contentRoot).TransformPoint(new Windows.Foundation.Point(0, 0));
                    var rect = new Windows.Foundation.Rect(tl.X, tl.Y, tb.ActualWidth, tb.ActualHeight);

                    if (rect.Contains(pt))
                    {
                        var area = tb.ActualWidth * tb.ActualHeight;
                        if (area < bestArea)
                        {
                            bestArea = area;
                            best = tb;
                        }
                    }
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:515", __ex); }
            }

            var count = VisualTreeHelper.GetChildrenCount(n);
            for (var i = 0; i < count; i++) Walk(VisualTreeHelper.GetChild(n, i));
        }

        Walk(node);
        return best;
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            var dp = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            dp.SetText(text);
            Clipboard.SetContent(dp);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:537", __ex); }
    }

    private static async Task PasteFromClipboardAsync(TextBox tb)
    {
        try
        {
            var view = Clipboard.GetContent();
            if (view is null || !view.Contains(StandardDataFormats.Text)) return;

            var text = await view.GetTextAsync();
            if (string.IsNullOrEmpty(text)) return;

            
            tb.SelectedText = text;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:556", __ex); }
    }

    public App()
    {
        // 首屏联网审计（2026-12-19，清单 04）：诊断开关只影响本次运行，不写任何设置。
        var argv = Environment.GetCommandLineArgs();
        if (Core.NetAudit.TryParse(argv, out var auditSeconds))
            Core.NetAudit.Start(auditSeconds);

        
        
        
        
        
        
        
        
        
        
        
        

        for (var i = 0; i < argv.Length - 1; i++)
        {
            if (!argv[i].Equals(Services.LeftoverCleaner.ApplySwitch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Core.ElevationGuard.Verify(argv[i + 1], out var why))
            {
                Core.AppLog.Warning("elevate", $"拒绝未签名清单：{why}");
                Environment.Exit(0);
                return;
            }
            Services.LeftoverCleaner.ApplyManifestElevated(argv[i + 1]);
            Environment.Exit(0);
            return;
        }

        
        
        
        for (var i = 0; i < argv.Length - 1; i++)
        {
            if (!argv[i].Equals(Services.StartupItems.AdminSwitch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Core.ElevationGuard.Verify(argv[i + 1], out var why))
            {
                Core.AppLog.Warning("elevate", $"拒绝未签名清单：{why}");
                Environment.Exit(0);
                return;
            }
            Services.StartupItems.ApplyElevated(argv[i + 1]);
            Environment.Exit(0);
            return;
        }

        
        
        
        
        
        for (var i = 0; i < argv.Length - 1; i++)
        {
            if (!argv[i].Equals(Services.PageFileService.AdminSwitch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Core.ElevationGuard.Verify(argv[i + 1], out var why))
            {
                Core.AppLog.Warning("elevate", $"拒绝未签名清单：{why}");
                Environment.Exit(0);
                return;
            }
            Services.PageFileService.ApplyElevated(argv[i + 1]);
            Environment.Exit(0);
            return;
        }

        
        
        
        
        for (var i = 0; i < argv.Length - 1; i++)
        {
            if (!argv[i].Equals(Services.SystemRepair.AdminSwitch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Core.ElevationGuard.Verify(argv[i + 1], out var why))
            {
                Core.AppLog.Warning("elevate", $"拒绝未签名清单：{why}");
                Environment.Exit(0);
                return;
            }
            Services.SystemRepair.RunElevated(argv[i + 1]);
            Environment.Exit(0);
            return;
        }

        
        
        
        for (var i = 0; i < argv.Length - 1; i++)
        {
            var isFull = argv[i].Equals(Services.LeftoverDoctor.FullSwitch, StringComparison.OrdinalIgnoreCase);
            var isScan = argv[i].Equals(Services.LeftoverDoctor.ScanSwitch, StringComparison.OrdinalIgnoreCase);
            if (!isFull && !isScan) continue;

            
            
            
            
            
            
            var code = Task.Run(() => Services.LeftoverDoctor.RunAsync(argv[i + 1], isScan))
                           .GetAwaiter().GetResult();

            Environment.Exit(code);
            return;
        }

        InitializeComponent();
        UnhandledException += OnUnhandledException;

        
        
        
        
        
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

        
        Core.AppLog.ContextProvider = CurrentScene;

        
        
        

        
        
        // 单实例互斥量：先创建/打开，再 WaitOne(0) 抢占。
        // 旧实例若是崩溃退出（例如 WinUI 收尾阶段异常），互斥量处于「废弃」状态：
        // WaitOne 会抛 AbandonedMutexException，但所有权已经交给我们 —— 视为首个实例继续启动。
        // 直接 new Mutex(initiallyOwned: true) 会因这个异常让重启的新实例死在启动路上。
        var mutex = new Mutex(initiallyOwned: false, Core.ShellConfig.MutexName, out _);
        bool isFirstInstance;
        try
        {
            isFirstInstance = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            isFirstInstance = true;
        }

        if (isFirstInstance)
        {
            _instanceMutex = mutex;
            TryCreateActivateSignal();
            return;
        }

        if (Core.NetAudit.Requested)
        {
            // 审计采样要能独立启动：即使已有实例在运行，也不转交参数、不弹「已在运行」。
            _instanceMutex = mutex;
            return;
        }

        
        
        
        
        
        
        
        
        
        
        mutex.Dispose();

        
        
        try
        {
            if (Services.AppLinks.ExtractFromCommandLine() is { Length: > 0 } incoming)
            {
                Services.AppLinks.Queue(incoming);
                Core.AppLog.Info("links", "已把链接转交给正在运行的实例：" + incoming);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("links", "转交链接失败: " + ex.Message);
        }

        // 右键菜单：应用已经在跑时，把「要打开的文件」交给现有实例，别让参数白丢。
        try
        {
            CaptureShellTarget();
            if (_shellTarget is { } pending)
            {
                Services.ShellTargetQueue.Write(pending.Kind, pending.Path);
                Core.AppLog.Info("shell", $"已把右键目标转交给正在运行的实例：{pending.Kind} {pending.Path}");
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("shell", "转交右键目标失败: " + ex.Message);
        }

        if (WakeUpExistingInstance(out var knocked))
        {
            // 只有「叫不醒对方」时才提示一次（2026-11-27）：
            // 正常双击图标时窗口已经被叫出来了，再弹一个模态框只会挡住刚亮起来的主界面。
            if (!knocked) NotifyAlreadyRunning();

            Environment.Exit(0);
            return;
        }

        
        if (!ReacquireInstanceLock()) { NotifyAlreadyRunning(); Environment.Exit(0); return; }
        TryCreateActivateSignal();
    }

    private static Mutex? _instanceMutex;

    internal static bool ReacquireInstanceLock()
    {
        var handle = new Mutex(false, Core.ShellConfig.MutexName);
        try { if (!handle.WaitOne(0)) { handle.Dispose(); return false; } }
        catch (AbandonedMutexException) { }
        _instanceMutex = handle;
        return true;
    }

    /// <summary>
    /// 重启前主动交出单实例锁（必须在持有它的 UI 线程调用）：
    /// 新实例由 explorer 拉起，若旧实例还没退完仍占着互斥量，新实例会被当成「已有实例」直接退出。
    /// </summary>
    internal static void ReleaseInstanceLock()
    {
        var mutex = _instanceMutex;
        _instanceMutex = null;
        if (mutex is null) return;
        try { mutex.ReleaseMutex(); } catch { }
        try { mutex.Dispose(); } catch { }
    }

    
    private static EventWaitHandle? _activateSignal;

    
    
    
    
    
    
    
    
    private static string? _startupLink;

    
    public static string? TakeStartupLink()
    {
        var link = _startupLink;
        _startupLink = null;
        return link;
    }

    private static (string Kind, string Path)? _shellTarget;

    /// <summary>取走右键菜单带过来的文件（只消费一次）。</summary>
    public static (string Kind, string Path)? TakeShellTarget()
    {
        var target = _shellTarget;
        _shellTarget = null;
        return target;
    }

    /// <summary>右键菜单启动参数：--md / --color / --qr / --hash 后面跟文件路径。</summary>
    private static void CaptureShellTarget()
    {
        var argv = Environment.GetCommandLineArgs();

        for (var i = 0; i < argv.Length - 1; i++)
        {
            var kind = argv[i].ToLowerInvariant() switch
            {
                "--md" => "md",
                "--color" => "color",
                "--qr" => "qr",
                "--hash" => "hash",
                "--ghost" => "ghost",
                _ => null,
            };

            if (kind is null) continue;

            var path = (argv[i + 1] ?? "").Trim().Trim('"');

            // 幽灵文件清理针对的是**文件夹**，其余几项针对文件 —— 两种都要认
            if (path.Length == 0
                || (!System.IO.File.Exists(path) && !System.IO.Directory.Exists(path))) continue;

            _shellTarget = (kind, path);
            Core.AppLog.Info("shell", $"右键菜单打开：{kind} {path}");
            return;
        }
    }

    
    
    
    
    
    
    
    
    
    private static bool _oobePending;

    
    
    
    
    
    internal static bool ShellDeferredForOobe { get; private set; }

    /// <summary>本趟是否自动更新后只进托盘的重启（2026-12-26 启动画面判定用）。</summary>
    internal static bool RelaunchedToTray { get; private set; }

    /// <summary>本趟是否由右键菜单带文件参数启动。</summary>
    internal static bool HasShellTarget { get; private set; }

    /// <summary>独立启动画面显示时，首屏就绪后是否亮出主窗口并补弹更新日志。</summary>
    internal static bool ActivateOnSplashDismiss { get; set; }
    internal static bool FlushChangelogOnSplashDismiss { get; set; }

    /// <summary>首页横幅等本地首屏视觉元素就绪时触发一次，独立启动画面据此撤出。</summary>
    internal static event Action? FirstScreenReady;

    internal static void NotifyFirstScreenReady() => FirstScreenReady?.Invoke();

    
    private static void TryCreateActivateSignal()
    {
        try
        {
            _activateSignal = new EventWaitHandle(
                initialState: false, EventResetMode.AutoReset, Core.ShellConfig.ActivateEventName);
        }
        catch (Exception ex)
        {
            _activateSignal = null;
            Core.AppLog.Info("single", "叫醒事件建不出来: " + ex.Message);
        }
    }

    
    
    
    
    /// <summary>
    /// 上一个实例还在跑时，把它的窗口叫出来。
    /// <para>
    /// <paramref name="knocked"/> = 叫醒事件是否真的发出去了。<c>false</c> 表示没叫到人，
    /// 调用方据此决定要不要给用户一句提示（见 <see cref="NotifyAlreadyRunning"/>）。
    /// </para>
    /// <para>
    /// ⚠️ 2026-11-27 修：原来 30 次都打不开事件就直接 <c>return true</c>（当成"对方还活着"），
    /// 上层据此静默 <c>Environment.Exit(0)</c> —— 用户点桌面图标没任何反应，只当软件坏了，
    /// 而且会永久如此（下一次点击还是这条路）。现在分两种情况：
    /// · 互斥体还被人占着 → 对方确实在跑，本实例该退，但**要给用户一句提示**；
    /// · 互斥体空着 → 对方其实已经退出了（只是事件没建起来），本实例应该接管。
    /// </para>
    /// </summary>
    private static bool WakeUpExistingInstance(out bool knocked)
    {
        knocked = false;

        var name = Core.ShellConfig.ActivateEventName;

        for (var attempt = 0; attempt < 30 && !knocked; attempt++)
        {
            try
            {
                using var handle = EventWaitHandle.OpenExisting(name);
                handle.Set();
                knocked = true;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(100);
            }
            catch (Exception ex)
            {
                Core.AppLog.Info("single", "叫醒事件打不开: " + ex.Message);
                return true;
            }
        }

        if (!knocked)
        {
            // 事件建不起来时，互斥体是唯一可靠的"对方还在不在"信号
            try
            {
                using var probe = new Mutex(initiallyOwned: false, Core.ShellConfig.MutexName);
                if (probe.WaitOne(0))
                {
                    Core.AppLog.Info("single", "叫醒事件打不开，但互斥体已空 → 对方已退出，本实例接管");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Core.AppLog.Info("single", "探测互斥体失败: " + ex.Message);
            }

            Core.AppLog.Warn("single", "叫醒事件 30 次都打不开，对方可能正在运行但无法被唤醒");
            return true;
        }

        
        // 叫醒事件 Set 成功本身就证明对方进程还活着（句柄是对方建的），
        // 它会继续持有互斥体；这里固定白等 1.2 秒再探测没有任何意义 —— 直接退。
        return true;
    }

    private static async System.Threading.Tasks.Task RecoverProxyAsync()
    {
        try
        {
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Environment.ProcessPath!, "--recover-local-proxy") { UseShellExecute = true, Verb = "runas" });
            if (child != null)
            {
                await child.WaitForExitAsync();
                if (child.ExitCode == 0) return;
            }
        }
        catch (Exception ex) { Core.AppLog.Warn("local-proxy", ex.Message); }
        MessageBoxW(IntPtr.Zero, "网络恢复未完成。请检查 hosts 文件是否被占用，稍后重试。", "ClassSoftwareHub", 0x30);
    }

    /// <summary>
    /// 「程序已经在运行」的提示（第二个实例退出前弹一次）。
    /// <para>
    /// 为什么用原生 MessageBox 而不是 WinUI 的对话框：这里还在 <c>App</c> 构造阶段，
    /// 没有任何窗口也没有 XamlRoot —— <c>ContentDialog</c> / <c>MessageDialog</c> 这时候都用不了。
    /// 而且紧接着就要 <c>Environment.Exit(0)</c>，异步弹窗会被这一句直接杀掉。
    /// </para>
    /// </summary>
    private static void NotifyAlreadyRunning()
    {
        try
        {
            const uint mbIconInformation = 0x40;
            const uint mbOk = 0x0;

            MessageBoxW(
                IntPtr.Zero,
                "程序已经在运行了。\n如果窗口没有出现，请从任务栏右下角的托盘图标里打开。",
                "ClassSoftwareHub",
                mbOk | mbIconInformation);
        }
        catch (Exception ex)
        {
            // 提示弹不出来也不能影响退出
            Core.AppLog.Info("single", "提示「已在运行」失败: " + ex.Message);
        }
    }

    [System.Runtime.InteropServices.DllImport(
        "user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        
        
        
        var hadSettingsFile = System.IO.File.Exists(Settings.FilePath);

        Settings.Load();

#if DEBUG
        
        
        var previewOobe = Environment.GetCommandLineArgs().Any(a =>
            a.Equals("--oobe-preview", StringComparison.OrdinalIgnoreCase));
        if (previewOobe)
        {
            _oobePending = true;
        }
        else
#endif
        
        
        if (!hadSettingsFile || Settings.Current.OobeState == OobeStates.Pending)
        {
            Settings.Current.OobeState = OobeStates.Pending;
            Settings.Save();                 
            _oobePending = true;
        }

        
        
        
        
        SetupTextEditContextMenu();

        // 设置里选了「下次启动时安装」：在创建任何界面之前把待装包装掉（2026-12-05）。
        // 返回 true = 已安排安装并结束进程，后面不用再建窗口。
        // ⛔ 首次运行的引导流程里不做 —— 那会儿还没有"下次启动"这回事。
        if (!_oobePending && Services.Updating.UpdateFlow.TryInstallOnNextLaunch()) return;

        
        
        
        
        
        
        
        try
        {
            Services.LegacyCleanup.Run();
            Services.LogHome.MigrateLegacy();
            Services.LogHome.Ensure();
            Services.CacheHome.Ensure();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:1014", __ex); }

        // 共享层（2026-12-05）：与 Win7 版共用同一份源码，默认宿主已绑定本仓库的
        // AppLog / ShellConfig / DeviceFingerprint，不需要初始化。
        // 1) 设备标识预热丢到后台线程（WinRT 激活要加载 DLL，别顶到首帧）；
        // 2) 在线心跳是后台行为，失败静默、按指数退避，不影响界面。
        _ = System.Threading.Tasks.Task.Run(static () => ClassSoftwareHub.Shared.Backend.DeviceIdentity.WarmUp());
        ClassSoftwareHub.Shared.Backend.PresenceHeartbeat.Start();

        // 共享层的联网后端要建"带鉴权"的客户端，但两个仓库的鉴权类名不同（桌面 AuthHandler、
        // Win7 ClientAuthHandler），所以由这里用一行装进来。共享层本身不认识任何鉴权类。
        ClassSoftwareHub.Shared.SharedHost.AuthWrapper =
            static inner => new Services.License.AuthHandler(inner);

        // 共享层的后台轮询（教室喊话）收到消息要回 UI 线程才能建窗口。
        // ⛔ 调度器必须**当场抓**再闭包捕获：DispatcherQueue.GetForCurrentThread() 在后台线程
        //    返回 null，写进委托内部等于永远拿不到。
        var uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        ClassSoftwareHub.Shared.SharedHost.UiPost = action =>
        {
            if (uiQueue is not null && uiQueue.TryEnqueue(() => action())) return;
            Core.AppLog.Warn("ui", "UI 调度器不可用，本次界面更新已跳过");
        };

        Telemetry = new NoopTelemetryService(Settings);
        Telemetry.Track("app_launch", new Dictionary<string, object?>
        {
            ["shellVersion"] = Core.ShellConfig.ShellVersion,
            ["osBuild"] = Environment.OSVersion.Version.Build
        });

        
        
        
        
        
        
        
        
        
        
        
        
        
        try { _startupLink = Services.AppLinks.ExtractFromCommandLine(); }
        catch (Exception ex) { Core.AppLog.Warn("links", ex.Message); }
        StartActivateListener();

        
        
        // 自动更新重启回来的这一趟只进托盘，不抢前台（2026-12-05）：
        // 「下载完成后自动安装」是用户没点任何按钮触发的，装完再把窗口顶到前台就是打扰。
        // 标记只认一次，用户手动再开应用时恢复正常。
        var relaunchedToTray = Services.Updating.UpdateFlow.ConsumeTrayRelaunchFlag();
        RelaunchedToTray = relaunchedToTray;
        HasShellTarget = _shellTarget is not null;

        // 右键带文件、命令面板与托盘重启不抢占主窗口。
        var (startupHidesWindow, deferForOobe) = Core.StartupRules.Window(
            Environment.GetCommandLineArgs(), relaunchedToTray, Core.NetAudit.Requested, HasShellTarget, _oobePending);

        ShellDeferredForOobe = deferForOobe;

        try
        {
            MainWindow = new MainWindow();
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("startup", "主窗口构造失败: " + ex);
        }

        // 诊断：--crash-test 在首次激活时抛一个 UI 异常，用来验收崩溃日志与「不吞异常」（2026-12-19，清单 04）。
        // 只由显式启动参数触发，正常使用不会命中；⛔ 不要在界面或文档里向用户暴露这个参数。
        if (MainWindow is { } crashProbe
            && Environment.GetCommandLineArgs().Any(a => a.Equals("--crash-test", StringComparison.OrdinalIgnoreCase)))
        {
            crashProbe.Activated += static (_, _) =>
                throw new InvalidOperationException("诊断注入：验证崩溃日志与未处理异常策略");
        }

        // 更新日志：升级后首次真正打开主界面时自动弹（2026-12-13）。
        // 全新安装 / 首次配置不弹，只记下当前版本，免得新装也报「本次更新」；
        // 静默 / 自动更新后的托盘启动先不弹，等用户唤回主界面（ShowFromTray）时再补。
        var changelogPending = hadSettingsFile
            && !_oobePending
            && !string.Equals(Settings.Current.LastChangelogVersion, Core.ShellConfig.ShellVersion, StringComparison.Ordinal);

        if (!hadSettingsFile || _oobePending)
        {
            Settings.Current.LastChangelogVersion = Core.ShellConfig.ShellVersion;
            Settings.Save();
        }
        else if (changelogPending && MainWindow is not null)
        {
            MainWindow.PendingChangelog = true;
        }

        // 必须先解析再取走：原先 TakeShellTarget 排在 CaptureShellTarget 前面，
        // 冷启动带 --md 时目标为空，文件被静默丢掉、只亮主窗口。
        CaptureShellTarget();

        // 右键菜单要打开的东西与主窗口无关，直接开独立窗口，别等主界面首帧。
        // TakeShellTarget 会清空字段，先留一份标志：下面是就地开窗，不能靠 _shellTarget 判断从何而来。
        var fromShellMenu = false;
        if (TakeShellTarget() is { } shellTarget)
        {
            fromShellMenu = true;
            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            if (dispatcher is null)
            {
                Services.ShellLauncher.Open(shellTarget.Kind, shellTarget.Path);
            }
            else
            {
                dispatcher.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => Services.ShellLauncher.Open(shellTarget.Kind, shellTarget.Path));
            }
        }

        // 仅调试：`--snip-test` 直接拉起框选层。自动化验证截图外观/交互用，
        // Release 构建里这段不存在（2026-12-06）。
#if DEBUG
        var snipTest = Environment.GetCommandLineArgs().Any(a =>
            a.Equals("--snip-test", StringComparison.OrdinalIgnoreCase));

        // 仅调试：`--snip-test-scroll` 直接落到「长截屏」方式（自动化验证用）
        var snipTestScroll = Environment.GetCommandLineArgs().Any(a =>
            a.Equals("--snip-test-scroll", StringComparison.OrdinalIgnoreCase));
#else
        var snipTest = false;
        var snipTestScroll = false;
#endif

        if (snipTestScroll) snipTest = true;

        // ⛔ startupHidesWindow 必须参与这里的判断（2026-12-27 补）：
        // 自动更新后的托盘重启此前只算了标志、却没拦住 Activate 与更新日志，
        // 结果装完仍弹主界面并立刻弹更新日志。现在保持隐藏，等用户从托盘唤回时再补弹更新日志。
        if (!deferForOobe && !fromShellMenu && !snipTest)
        {
            if (startupHidesWindow)
            {
                // 隐藏启动（开机自启 --minimized、自动更新后的托盘重启、--palette 等）：
                // 主窗口不 Activate、也不弹更新日志，但首次启动该做的事（侧边栏、面板、检查更新）
                // 不能跟着省掉 —— 否则侧边栏要等用户手动点开主界面才出来（2026-12-29 修）。
                try { MainWindow?.BeginHiddenStartup(); }
                catch (Exception ex) { Core.AppLog.Warn("startup", "隐藏启动初始化失败：" + ex.Message); }

                if (relaunchedToTray)
                    Core.AppLog.Info("startup", "自动更新后的重启，主窗口保持在托盘，更新日志留待唤回时展示");
                else
                    Core.AppLog.Info("startup", "本次为隐藏启动（--minimized / 面板等），主窗口不亮出");
            }
            else if (Services.LaunchSplash.IsShowing)
            {
                // 独立启动画面还在：主窗口先不 Activate，等首屏加载好再一起亮出
                ActivateOnSplashDismiss = true;
                FlushChangelogOnSplashDismiss = true;
            }
            else
            {
                try
                {
                    MainWindow?.Activate();
                }
                catch (Exception ex)
                {
                    Core.AppLog.Info("startup", "主窗口 Activate 失败: " + ex);
                }

                // 普通（非静默）启动：主界面一显示就补弹更新日志（2026-12-13）
                try { MainWindow?.FlushPendingChangelogNow(); } catch { /* 弹窗失败不影响启动 */ }
            }
        }
        else if (fromShellMenu)
        {
            // 右键菜单进来的这一趟：主界面不显示，只把对应的小窗口开出来。
            Core.AppLog.Info("startup", "本次由右键菜单启动，主窗口保持隐藏");
        }
        else
        {
            Core.AppLog.Info("startup", "本次是新装首启：主窗口先不显示，等初次配置走完");
        }

        if (snipTest)
        {
            // 等主窗口那套收尾跑完再抓屏，免得把启动中的界面照进去
            Core.AppLog.Info("startup", "调试模式：直接打开框选层");
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()
                ?.TryEnqueue(() => Views.SnipOverlayWindow.Begin(900, snipTestScroll));
        }

        // U 盘浮窗（2026-12-25）：没有 U 盘时什么都不显示；启动时若已插着 U 盘，只显示贴边气泡（不强行展开）。
        // 首次配置 / 右键菜单单独开窗时不凑热闹。
        if (!_oobePending && !fromShellMenu && !snipTest)
        {
            try { Views.UsbArrivalFlyoutWindow.Initialize(); }
            catch (Exception ex) { Core.AppLog.Exception("startup", ex, "初始化 U 盘浮窗"); }
        }


        
        
        
        
        try
        {
            Services.AppLinks.RegisterProtocol();
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("links", "启动时准备应用链接失败: " + ex.Message);
        }

        // 右键菜单：每次启动按开关重写一遍，顺带修正 exe 路径变化（调试目录 / 安装目录）。
        try
        {
            if (Settings.Current.ShellMenuEnabled) Services.ShellMenu.Apply(true);
            else Services.ShellMenu.Remove();

            // Win11 经典菜单：同样是幂等写入，开关关着时删键（Win10 上这一步等于什么都不做）
            Services.ShellMenu.ApplyClassicMenu(Settings.Current.ClassicShellMenu);
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("shell", "启动时处理右键菜单失败: " + ex.Message);
        }

        
        
        
        
        
        try
        {
            if (MainWindow?.Content is FrameworkElement contentRoot)
            {
                _contentRoot = contentRoot;      

                
                contentRoot.AddHandler(UIElement.RightTappedEvent,
                                       new RightTappedEventHandler(OnRootRightTapped), true);

                
                contentRoot.AddHandler(UIElement.PointerPressedEvent,
                                       new PointerEventHandler(OnRootPointerPressed), true);
                contentRoot.AddHandler(UIElement.PointerReleasedEvent,
                                       new PointerEventHandler(OnRootPointerReleased), true);

                Core.AppLog.Info("ui", "文本框右键菜单：已挂右键钩子（鼠标=按下/抬起，触摸=长按）");
            }
            else
            {
                Core.AppLog.Warning("ui", "文本框右键菜单：MainWindow.Content 不是 UIElement，兜底钩子没挂上");
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Error("ui", "文本框右键菜单兜底挂载失败：" + ex.Message);
        }

        
        
        if (MainWindow is null)
            Core.AppLog.Info("startup", "主窗口未能建立，应用将停在「只有侧边栏」的状态");

        
        
        
        
        
        
        if (!startupHidesWindow && !deferForOobe) MainWindow?.ArmStartupVisibleWatchdog();

        
        
        
        Data.EasiNoteGuard.Start();
        Data.ProcessGuard.Start();

        
        
        
        
        Data.AutoShutdown.Start();

        
        
        try
        {
            Services.PptTouch.Start();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("ppttouch", ex, "启动轻点翻页");
        }

        try
        {
            // 加速仅本次运行有效：冷启动一律复位为关闭，绝不按上次状态自动拉起提权辅助进程弹 UAC
            Services.LocalProxy.LocalProxyService.ResetOnStartup();
            if (!startupHidesWindow && !deferForOobe)
                Services.LocalProxy.LocalProxySystemProxy.ConfirmLegacyRecovery(url =>
                    MessageBoxW(IntPtr.Zero, $"检测到本机自动代理脚本 {url}。它可能属于旧版加速或其他软件。仅在确认属于本应用时选择“是”，以还原旧设置或清除此脚本。若不确定，请选“否”保留。",
                        "ClassSoftwareHub", 0x124) == 6);
            if (!startupHidesWindow && Services.LocalProxy.ProxyAccelerationService.NeedsRecovery &&
                MessageBoxW(IntPtr.Zero, "检测到全局加速清理记录。是否授权检查并还原本应用的 hosts 规则和证书？",
                    "ClassSoftwareHub", 0x124) == 6)
                _ = RecoverProxyAsync();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("local-proxy", ex, "启动本地反代");
        }

        
        
        
        
        
        Services.VirtualKeyboardRetire.Run();

        
        
        Services.Updating.InstallerCleanup.Start();

        
        
        Services.CacheHome.Start();

        // 文件快搜的索引晚几秒再碰磁盘：启动那几秒要抢首帧、读内容包
        try
        {
            Services.FileSearchService.Current.EnsureStarted(5000);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("file-search", ex, "启动文件索引");
        }

        
        
        Services.LogHome.Start();

        
        
        
        
        Services.MirrorSign.LogKeyStatus();

        
        
        try
        {
            Services.AnnounceService.Start();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("announce", ex, "启动喊话轮询");
        }

        
        try
        {
            Services.AnnounceLanService.Start();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("announce-lan", ex, "启动局域网通道");
        }

        
        
        if (deferForOobe)
        {
#if DEBUG
            if (previewOobe) Views.WelcomeWindow.ShowPreview(EndOobeAndShowMainWindow);
            else
#endif
            Views.WelcomeWindow.ShowForFirstRun(EndOobeAndShowMainWindow);
        }
    }

    
    
    
    
    
    
    
    
    private static void EndOobeAndShowMainWindow()
    {
        Core.AppLog.Info("oobe", "初次配置结束，显示主窗口");

        
        try
        {
            MainWindow?.StartShell();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("oobe", ex, "向导结束后初始化 Shell 失败");
        }

        try
        {
            MainWindow?.Activate();
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("oobe", "初次配置结束后激活主窗口失败：" + ex.Message);
        }

        try
        {
            MainWindow?.ArmStartupVisibleWatchdog();
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("oobe", "主窗口可见性兜底安装失败：" + ex.Message);
        }
    }

    
    
    
    
    
    
    
    
    private static void StartActivateListener()
    {
        var signal = _activateSignal;
        if (signal is null) return;

        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null) return;

        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (!signal.WaitOne()) break;
                }
                catch
                {
                    break;
                }

                
                Core.AppLog.Info("single", "收到唤醒请求");

                queue.TryEnqueue(() =>
                {
                    var win = MainWindow;

                    
                    
                    
                    
                    if (win is null)
                    {
                        Core.AppLog.Info("single", "主窗口不存在，唤醒请求无人处理（见同日的 [startup] 记录）");
                        return;
                    }

                    // 右键菜单：只开对应的小窗口，不把主界面叫到前台。
                    try
                    {
                        if (Services.ShellTargetQueue.TryTake() is { } target)
                        {
                            Core.AppLog.Step("single", $"唤醒请求要打开：{target.Kind} {target.Path}");
                            Services.ShellLauncher.Open(target.Kind, target.Path);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Core.AppLog.Warn("shell", "处理唤醒带来的右键目标失败：" + ex.Message);
                    }

                    try
                    {
                        win.ShowFromTray();
                    }
                    catch (Exception ex)
                    {
                        Core.AppLog.Info("single", "叫醒主窗口失败: " + ex.Message);
                    }

                    
                    
                    
                    try
                    {
                        var link = Services.AppLinks.TryTakeQueued();
                        if (link is { Length: > 0 })
                        {
                            Core.AppLog.Step("single", "唤醒请求带着链接：" + link);
                            _ = win.HandleAppUriAsync(link);
                        }
                    }
                    catch (Exception ex)
                    {
                        Core.AppLog.Warn("links", "处理唤醒带来的链接失败：" + ex.Message);
                    }
                });
            }
        })
        {
            IsBackground = true,
            Name = "csh-activate-listener",
        };

        listener.Start();
    }

    
    
    
    
    
    private static string CurrentScene()
    {
        try
        {
            var s = "page=" + Pages.ShellPage.CurrentTag;
            if (MainWindow?.AppWindow is { } win) s += $" window={win.Size.Width}x{win.Size.Height}";
            return s;
        }
        catch { return ""; }
    }

    
    
    
    
    private static void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Core.CrashReporter.Record($"CLR 未处理异常（即将终止={e.IsTerminating}）", ex);
        }
        else
        {
            Core.CrashReporter.RecordRaw(
                "CLR 未处理异常",
                $"即将终止={e.IsTerminating} 对象={e.ExceptionObject}");
        }
    }

    
    
    
    
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try { Core.AppLog.Exception("crash", e.Exception, "后台任务未观察异常（已吞，不升级为进程级）"); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:1520", __ex); }
        try { e.SetObserved(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:1521", __ex); }
    }

    
    
    
    
    
    
    
    
    private static void OnProcessExit(object? sender, EventArgs e)
    {
        try
        {
            Core.NetAudit.FlushIfActive();
            if (!Services.LogHome.Established) return;
            var code = Environment.ExitCode;
            Core.AppLog.Info("exit", code == 0
                ? "进程正常终止（退出码 0）"
                : $"进程异常终止（退出码 {code}）");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("App", "App.xaml.cs:1539", __ex); }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        var ex = e.Exception;
        var layoutCycle = ex is Microsoft.UI.Xaml.LayoutCycleException;

        try { Telemetry.TrackException(ex, layoutCycle ? "xaml_layout_cycle" : "xaml_unhandled"); }
        catch (Exception trackEx)
        {
            Core.AppLog.Swallow("App", "App.xaml.cs:OnUnhandledException.Telemetry", trackEx);
        }

        if (layoutCycle)
        {
            // 布局循环是 XAML 已知的非致命情况，记一条后继续运行。
            Core.AppLog.Exception("crash", ex, "XAML 布局循环（可忽略，不致命）");
            e.Handled = true;
            return;
        }

        // 2026-12-19（清单 04）：Release 不再统一吞掉 UI 未处理异常。
        // 实测 WinUI 3：只设 e.Handled = false 并不会让进程退出，异常会被框架再抛一次后继续运行
        // （2026-12-19 自测 --crash-test 发现进程仍在跑、crash.log 记了两遍）。
        // 所以这里记录完整现场后显式结束进程（非零退出码），不再带病继续、也不停在白屏上。
        if (Interlocked.Exchange(ref _crashExiting, 1) == 0)
            Core.CrashReporter.Record("XAML 未处理异常", ex);
        e.Handled = true;
        try { Environment.Exit(1); } catch { /* 退出失败交给运行时兜底 */ }
    }

    /// <summary>正在因未处理异常退出（防 WinUI 重复派发同一异常时重复记崩溃日志）。</summary>
    private static int _crashExiting;
}
