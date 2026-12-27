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

public sealed partial class MainWindow
{

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

    private const int WM_SETICON = 0x0080;

    private const uint IMAGE_ICON = 1;

    private const uint LR_LOADFROMFILE = 0x0010;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint load);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private bool _iconApplied;

    private static string IconPath()
    {
        var ico = EmbeddedAssets.ExtractToCache("AppIcon.ico", "app-icon.ico");
        if (!string.IsNullOrEmpty(ico) && System.IO.File.Exists(ico)) return ico;
        return Environment.ProcessPath ?? "";
    }

    private static string ToolIconPath()
    {
        var ico = EmbeddedAssets.ExtractToCache("ToolIcon.ico", "tool-icon.ico");
        if (!string.IsNullOrEmpty(ico) && System.IO.File.Exists(ico)) return ico;
        return IconPath();
    }

    private void ApplyWindowIcon(IntPtr hwnd)
    {
        var icon = IconPath();
        if (icon.Length == 0) return;

        try { _appWindow?.SetIcon(icon); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:65", __ex); }

        try
        {
            var big = LoadImage(IntPtr.Zero, icon, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
            var small = LoadImage(IntPtr.Zero, icon, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
            if (big != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, new IntPtr(1), big);
            if (small != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, IntPtr.Zero, small);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:74", __ex); }
    }

    private void ConfigureWindow()
    {
        
        
        try { SetCurrentProcessExplicitAppUserModelID("TinyNick.ClassSoftwareHub.Desktop"); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:82", __ex); }
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "AppWindow 获取失败（窗口管理功能全部降级）：" + ex.Message);
        }

        
        InitHotkeys();

        if (_appWindow is null) return;

        _appWindow.Title = ShellConfig.WindowTitle;
        Services.DisplayCapabilities.Refresh(this);

        try
        {
            ApplyWindowIcon(WindowNative.GetWindowHandle(this));
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:105", __ex); }

        
        try
        {
            var hwndForIcon = WindowNative.GetWindowHandle(this);
            Activated += (_, _) =>
            {
                if (_iconApplied) return;
                _iconApplied = true;
                ApplyWindowIcon(hwndForIcon);
            };
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:118", __ex); }

        try
        {
            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.IsMinimizable = true;
                presenter.PreferredMinimumWidth = 900;
                presenter.PreferredMinimumHeight = 600;
                presenter.IsAlwaysOnTop = _settings.Current.AlwaysOnTop;
            }

            // 置顶守卫只管侧边栏（2026-12-06 定）：主窗口置顶靠 presenter 写一次即可，
            // 守卫的设置项在「个性化选项」页，不该伸手管主窗口。
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:135", __ex); }

        try
        {
            LoadWindowBounds();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:141", __ex); }

        
        
        
        
        if (_settings.Current.AutoStart) ApplyAutoStart();

        _appWindow.Closing += (_, _) =>
        {
            Core.AppLog.Info("exit", "主窗 Closing#1 SaveWindowState");
            SaveWindowState(flush: true);
        };

        
        _appWindow.Closing += (_, args) =>
        {
            Core.AppLog.Info("exit", $"主窗 Closing: exitRequested={_exitRequested} "
                + $"closeToTray={_settings.Current.CloseToTray} trayReady={_tray?.IsReady}");
            if (_exitRequested || !_settings.Current.CloseToTray || _tray?.IsReady != true)
            {
                
                
                
                
                App.IsExiting = true;
                Core.AppLog.Info("exit", "主窗 Closing -> 放行（真的要走）");
                return;
            }
            args.Cancel = true;
            Core.AppLog.Info("exit", "主窗 Closing -> 取消（收进托盘）");
            HideToTray();
            ShowTrayHideHintOnce();
        };
        _appWindow.Changed += (_, args) =>
        {
            if (args.DidPositionChange) Services.DisplayCapabilities.Refresh(this);
            if (args.DidSizeChange || args.DidPositionChange || args.DidPresenterChange)
            {
                ApplyWindowRounding();   

                
                
                SaveWindowState();
            }

            
            
            
            if (args.DidPresenterChange && IsMinimized()) Services.MemoryTrimmer.TrimLater(2500);
        };

        
        
        
        Services.MemoryTrimmer.IsIdle = () => !IsWindowVisible(WindowNative.GetWindowHandle(this)) || IsMinimized();

        
        
        
        Services.MemoryTrimmer.StartWatch();
    }

    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;

        if (_appWindow is null) return;
        try
        {
            var bar = _appWindow.TitleBar;
            bar.ExtendsContentIntoTitleBar = true;
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;   
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "标题栏定制不可用：" + ex.Message);
        }

        UpdateCaptionButtonColors();
        ApplyWindowRounding();   
    }

    private void ApplyWindowRounding()
    {
        if (_appWindow is null) return;
        try
        {
            var maximized = _appWindow.Presenter is OverlappedPresenter p
                            && p.State == OverlappedPresenterState.Maximized;
            WindowChrome.SetRounded(WindowNative.GetWindowHandle(this), !maximized);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:235", __ex); }
    }

    private void UpdateCaptionButtonColors()
    {
        if (_appWindow is null) return;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        try
        {
            var bar = _appWindow.TitleBar;
            bar.ButtonForegroundColor = dark ? Colors.White : Color.FromArgb(255, 30, 30, 30);
            bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
            bar.ButtonHoverBackgroundColor = dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0);
            bar.ButtonPressedForegroundColor = dark ? Color.FromArgb(255, 200, 200, 200) : Color.FromArgb(255, 90, 90, 90);
            bar.ButtonInactiveForegroundColor = dark ? Color.FromArgb(160, 255, 255, 255) : Color.FromArgb(140, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:252", __ex); }
    }

    private DateTime _lastBoundsSave = DateTime.MinValue;

    private bool _windowBoundsLoaded;

    private void LoadWindowBounds()
    {
        if (_appWindow is null) return;

        var s = _settings.Current;
        var w = Math.Max(900, s.WindowWidth);
        var h = Math.Max(600, s.WindowHeight);

        
        
        
        
        
        
        var maxW = GetSystemMetrics(SmCxScreen);
        var maxH = GetSystemMetrics(SmCyScreen);
        if (GetWorkArea(out var work))
        {
            maxW = work.Right - work.Left;
            maxH = work.Bottom - work.Top;
        }
        if (maxW > 0) w = Math.Min(w, maxW);
        if (maxH > 0) h = Math.Min(h, maxH);

        _pendingMaximize = s.WindowMaximized;

        
        
        
        if (!_pendingMaximize) _appWindow.Resize(new SizeInt32(w, h));

        if (s.WindowLeft != int.MinValue && s.WindowTop != int.MinValue
            && IsVisibleOnAnyScreen(s.WindowLeft, s.WindowTop, w, h))
        {
            _pendingPosition = new PointInt32(s.WindowLeft, s.WindowTop);
        }

        
        
        Activated += (_, _) => ApplyPendingPlacement();

        StartBoundsWatch();

        _windowBoundsLoaded = true;
    }

    private PointInt32? _pendingPosition;

    private bool _placementDeferred;

    private bool _pendingMaximize;

    private bool _placementApplied;

    private void StartBoundsWatch()
    {
        try
        {
            
            _boundsTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            _boundsTimer.Interval = TimeSpan.FromSeconds(1.2);
            _boundsTimer.Tick += (_, _) => { try { SaveWindowState(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:320", __ex); } };
            _boundsTimer.Start();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:323", __ex); }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _boundsTimer;

    /// <summary>恢复窗口位置后延迟 600ms 再校一次的看门狗计时器（2026-12-19：原来是不可取消的 Task.Delay）。</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _placementSettleTimer;

    private void ApplyPendingPlacement()
    {
        if (_placementApplied || _appWindow is null) return;
        _placementApplied = true;
        try
        {
            ApplyPlacementCore();

            
            
            
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            if (queue is not null)
            {
                try { _placementSettleTimer?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:345", __ex); }
                var timer = queue.CreateTimer();
                _placementSettleTimer = timer;
                timer.Interval = TimeSpan.FromMilliseconds(600);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => { try { ApplyPlacementCore(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:350", __ex); } };
                timer.Start();
            }
        }
        catch (Exception ex) { Core.AppLog.Warn("shell", "恢复窗口位置失败：" + ex.Message); }
    }

    private void ApplyPlacementCore()
    {
        try
        {
            if (_appWindow is null) return;

            
            
            
            
            
            
            if (_startMinimized || _startPalette)
            {
                _placementDeferred = true;
                return;
            }

            
            
            
            
            
            
            
            
            
            if (_pendingMaximize)
            {
                if (_appWindow.Presenter is OverlappedPresenter op
                    && op.State != OverlappedPresenterState.Maximized)
                {
                    op.Maximize();
                }
                return;
            }

            if (_pendingPosition is { } p) _appWindow.Move(p);

            
            if (_appWindow.Presenter is OverlappedPresenter p2
                && p2.State != OverlappedPresenterState.Restored)
            {
                p2.Restore();
                var s = _settings.Current;
                _appWindow.Resize(new SizeInt32(Math.Max(900, s.WindowWidth), Math.Max(600, s.WindowHeight)));
                if (_pendingPosition is { } p3) _appWindow.Move(p3);
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:406", __ex); }
    }

    private static bool IsVisibleOnAnyScreen(int left, int top, int width, int height)
    {
        try
        {
            
            
            var pt = new NativePoint
            {
                X = left + Math.Min(200, width / 2),
                Y = top + Math.Min(120, height / 2)
            };
            return MonitorFromPoint(pt, MonitorDefaultToNull) != IntPtr.Zero;
        }
        catch
        {
            
            return true;
        }
    }

    private const uint MonitorDefaultToNull = 0;

    private const int SmCxScreen = 0;

    private const int SmCyScreen = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static bool GetWorkArea(out NativeRect rect)
    {
        rect = default;
        try { return SystemParametersInfo(SpiGetWorkArea, 0, ref rect, 0); }
        catch { return false; }
    }

    private const uint SpiGetWorkArea = 0x0030;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref NativeRect data, uint winIni);

    private void SaveWindowState(bool flush = false)
    {
        try
        {
            if (_appWindow is null || !_windowBoundsLoaded) return;

            
            
            
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rc)) return;

            
            
            if (!IsWindowVisible(hwnd)) return;

            var sizeW = rc.Right - rc.Left;
            var sizeH = rc.Bottom - rc.Top;
            var screenW = GetSystemMetrics(SmCxScreen);
            var screenH = GetSystemMetrics(SmCyScreen);

            
            
            
            
            
            
            if (_appWindow.Presenter is OverlappedPresenter p
                && (p.State == OverlappedPresenterState.Maximized
                    || p.State == OverlappedPresenterState.Minimized))
            {
                if (!_settings.Current.WindowMaximized)
                {
                    _settings.Current.WindowMaximized = true;
                    _settings.Save();
                }
                return;
            }

            
            var now = DateTime.UtcNow;
            if (!flush && (now - _lastBoundsSave) < TimeSpan.FromMilliseconds(700)) return;
            _lastBoundsSave = now;

            var s = _settings.Current;
            s.WindowMaximized = false;

            
            
            
            var dirty = false;

            if (sizeW > 0 && sizeH > 0 && (sizeW != s.WindowWidth || sizeH != s.WindowHeight))
            {
                s.WindowWidth = sizeW;
                s.WindowHeight = sizeH;
                dirty = true;
            }

            if (rc.Left != s.WindowLeft || rc.Top != s.WindowTop)
            {
                s.WindowLeft = rc.Left;
                s.WindowTop = rc.Top;
                dirty = true;
            }

            if (dirty)
            {
                try { _settings.Save(); }
                catch (Exception saveEx) { Core.AppLog.Exception("shell", saveEx, "写回窗口位置"); }
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Window.cs:546", __ex); }
    }

    private bool _activationPromptShowing;

    private void OnActivationRequired()
    {
        if (_activationPromptShowing) return;

        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_activationPromptShowing) return;

            
            if (Content?.XamlRoot is null) return;

            _activationPromptShowing = true;
            try
            {
                await Views.LicenseDialog.ShowAsync(Content.XamlRoot, fromGate: true);
            }
            catch (Exception ex)
            {
                AppLog.Exception("license", ex, "弹出激活引导");
            }
            finally
            {
                _activationPromptShowing = false;
            }
        });
    }

    private static Microsoft.UI.Xaml.Media.ImageSource? LoadAppIcon()
    {
        try
        {
            var path = EmbeddedAssets.ExtractToCache("AppIcon-512.png", "app-icon.png");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return new BitmapImage(new Uri(path));
        }
        catch { return null; }
    }

    public void SetBackdrop(string kind)
    {
        ApplyBackdrop(kind);
        _settings.Save();
    }

    /// <summary>
    /// 窗口背景：用 WinUI 自带的 SystemBackdrop（框架自己管 composition target，**不会静默失效**）。
    /// ⚠️ 不要改回手动 new MicaController/DesktopAcrylicController + AddSystemBackdropTarget ——
    /// 那套在启动早期挂载会静默失败（不报错但窗口死黑）。
    /// </summary>
    private void ApplyBackdrop(string kind)
    {
        kind = string.IsNullOrWhiteSpace(kind) ? "mica" : kind.Trim().ToLowerInvariant();
        Services.FrostedGlassBackdrop.Remove(this);
        var applied = false;

        if (kind == "frosted")
        {
            Services.FrostedGlassBackdrop.Apply(this, RootGrid);
            _settings.Current.Backdrop = kind;
            return;
        }

        try
        {
            SystemBackdrop = null;
            RootGrid.Background = null;

            if (kind == "mica")
            {
                if (MicaController.IsSupported())
                {
                    // MicaKind.Base = 普通云母（BaseAlt 在深色下会偏色发脏，别用）
                    SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
                    applied = true;
                }
            }
            else if (kind != "solid")
            {
                if (DesktopAcrylicController.IsSupported())
                {
                    SystemBackdrop = new DesktopAcrylicBackdrop();
                    applied = true;
                }
            }

            // 要的效果不支持 → 退到另一种，再不行纯色（保留用户选择，只上报实际生效值）
            if (!applied && kind != "solid")
            {
                if (MicaController.IsSupported())
                {
                    SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
                    kind = "mica";
                    applied = true;
                }
                else if (DesktopAcrylicController.IsSupported())
                {
                    SystemBackdrop = new DesktopAcrylicBackdrop();
                    kind = "acrylic";
                    applied = true;
                }
            }

            if (!applied)
            {
                SystemBackdrop = null;
                kind = "solid";
                RootGrid.Background = new SolidColorBrush(FallbackSolidColor());
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "背景设置失败，降级纯色：" + ex.Message);
            SystemBackdrop = null;
            kind = "solid";
            RootGrid.Background = new SolidColorBrush(FallbackSolidColor());
        }

        _settings.Current.Backdrop = kind;
    }

    private Color FallbackSolidColor()
        => RootGrid.ActualTheme == ElementTheme.Dark
            ? Color.FromArgb(255, 32, 32, 32)
            : Color.FromArgb(255, 243, 243, 243);

    public void SetTheme(string theme)
    {
        ApplyTheme(theme);
        _settings.Save();
    }

    private void ApplyTheme(string theme)
    {
        theme = string.IsNullOrWhiteSpace(theme) ? "system" : theme.Trim().ToLowerInvariant();
        RootGrid.RequestedTheme = theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        _settings.Current.Theme = theme;
        Services.ThemeHost.Notify();                     

        if (_settings.Current.Backdrop == "solid")
            RootGrid.Background = new SolidColorBrush(FallbackSolidColor());
        else
            ApplyBackdrop(_settings.Current.Backdrop);                             

        UpdateCaptionButtonColors();
        Services.ThemeBrush.Probe(RootGrid, "MainWindow.ApplyTheme(" + theme + ")");

    }

    public void SetAlwaysOnTop(bool value)
    {
        var s = _settings.Current;
        s.AlwaysOnTop = value;
        if (_appWindow?.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = value;
        _settings.Save();
    }

    public void SetTelemetryEnabled(bool value)
    {
        _settings.Current.TelemetryEnabled = value;
        _settings.Current.TelemetryAsked = true;
        _settings.Save();
    }

    public void SetAutoStart(bool value)
    {
        _settings.Current.AutoStart = value;
        ApplyAutoStart();
        _settings.Save();
    }

    public void SetMinimizeOnStart(bool value)
    {
        _settings.Current.MinimizeOnStart = value;
        ApplyAutoStart();
        _settings.Save();
    }

    public void SetCloseToTray(bool value)
    {
        _settings.Current.CloseToTray = value;
        _settings.Save();
    }

    public void SetPaletteOnTop(bool value)
    {
        _settings.Current.PaletteOnTop = value;
        _settings.Save();
        Views.ToolPaletteWindow.ApplyOnTopSetting();
    }
}
