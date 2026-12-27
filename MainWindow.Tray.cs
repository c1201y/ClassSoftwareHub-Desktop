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

    private TrayIcon? _tray;

    private TrayIcon? _trayTools;      

    private Action? _balloonAction;

    private void ShowBalloon(string title, string text, Action? onClick)
    {
        _balloonAction = onClick;
        try { _tray?.ShowBalloon(title, text); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Tray.cs:39", __ex); }
    }

    private void InitTray()
    {
        try
        {
            
            _tray = new TrayIcon(IconPath());
            _tray.LeftClick += ToggleMainWindow;
            _tray.CommandInvoked += OnTrayCommand;
            _tray.BalloonClicked += OnBalloonClicked;

            
            _tray.MenuRequested = (items, invoke) => Views.TrayMenuWindow.Show(items, invoke);

            // ⚠️ 这里才是托盘菜单的真正内容 —— TrayIcon.DefaultMenu() 只在 MenuItems 为空时兜底，
            //    加了自定义项之后永远走不到（2026-11-30 踩过：改了 DefaultMenu 却没反应）。
            _tray.MenuItems.Add(new TrayMenuItem { Text = "打开主界面", Command = "show", Glyph = "\uE80F", IsDefault = true });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "常用工具", Command = "palette", Glyph = "\uE71D" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "工具侧边栏", Command = "sidebar", Glyph = "\uE700" });
            _tray.MenuItems.Add(new TrayMenuItem { Separator = true });

            // 侧边栏里最常用的几件直接搬到托盘，讲台上不必先开主界面再点。
            _tray.MenuItems.Add(new TrayMenuItem { Text = "Markdown 写作", Command = "tool-markdown", Glyph = "\uE70F" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "文件快搜", Command = "file-search", Glyph = "\uE721" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "截屏贴图", Command = "screenshot", Glyph = "\uE722" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "自由视角", Command = "free-view", Glyph = "\uE890" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "放大镜", Command = "mag", Glyph = "\uE8A3" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "U 盘工具", Command = "usb-tool", Glyph = "\uE88E" });
            _tray.MenuItems.Add(new TrayMenuItem { Separator = true });

            _tray.MenuItems.Add(new TrayMenuItem { Text = "检查更新", Command = "update", Glyph = "\uE895" });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "重启应用", Command = "restart", Glyph = "\uE72C" });
            _tray.MenuItems.Add(new TrayMenuItem { Separator = true });
            _tray.MenuItems.Add(new TrayMenuItem { Text = "退出", Command = "exit", Glyph = "\uE7E8" });

            if (!_tray.Setup(ShellConfig.WindowTitle))
                Core.AppLog.Warn("tray", "托盘图标没挂上（挂不上时关闭窗口仍然直接退出）");

            // U 盘插拔监听挂在主托盘的消息窗口上（托盘图标本身没挂上时也能收到，只要窗口建出来了）
            Services.Usb.UsbInsertWatcher.Attach(_tray);

            
            _trayTools = new TrayIcon(ToolIconPath());
            _trayTools.LeftClick += () => Views.ToolPaletteWindow.TogglePalette();
            _trayTools.CommandInvoked += OnTrayCommand;
            _trayTools.MenuRequested = (items, invoke) => Views.TrayMenuWindow.Show(items, invoke);
            _trayTools.MenuItems.Add(new TrayMenuItem { Text = "打开常用工具", Command = "palette", IsDefault = true });
            _trayTools.MenuItems.Add(new TrayMenuItem { Text = "打开主界面", Command = "show" });
            _trayTools.MenuItems.Add(new TrayMenuItem { Separator = true });
            _trayTools.MenuItems.Add(new TrayMenuItem { Text = "退出", Command = "exit" });

            if (!_trayTools.Setup("常用工具"))
                Core.AppLog.Warn("tray", "「常用工具」托盘图标没挂上");

            
            
            
            
            
            

            
            Services.TeachingActions.StartFocusWatcher();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("tray", ex, "初始化托盘");
        }
    }

    private void OnBalloonClicked()
    {
        var action = _balloonAction;
        _balloonAction = null;

        if (action is not null)
        {
            try { action(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Tray.cs:114", __ex); }
            return;
        }

        
        ShowFromTray();
        _ = CheckUpdateManualAsync();
    }

    private void OnTrayCommand(string command)
    {
        switch (command)
        {
            case "show":
                ShowFromTray();
                break;
            case "palette":
                Views.ToolPaletteWindow.ShowTool();
                break;
            case "sidebar":
                Views.ToolSidebarWindow.ShowSidebar();
                break;

            // 2026-11-29：侧边栏里最常用的几件搬到托盘，讲台上不必先开主界面。
            case "tool-markdown":
                Views.Markdown.MicaEditorWindow.Show();
                break;
            case "file-search":
                Views.FileSearchWindow.Show();
                break;
            case "screenshot":
                Views.SnipOverlayWindow.Begin();
                break;
            case "free-view":
                Views.FreeViewWindow.Show();
                break;
            case "mag":
                Services.TeachingActions.Run("mag");
                break;
            case "usb-tool":
                OpenToolPage(typeof(Pages.UsbToolPage), null);
                break;

            case "update":
                ShowFromTray();
                _ = CheckUpdateManualAsync();
                break;
            case "restart":
                RestartApp();
                break;
            case "exit":
                ExitApp();
                break;
        }
    }

    public void ToggleMainWindow()
    {
        try
        {
            if (IsWindowVisible(WindowNative.GetWindowHandle(this))) HideToTray();
            else ShowFromTray();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("tray", ex, "托盘左键切换主窗口");
        }
    }

    private bool IsMinimized()
        => _appWindow?.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized;

    public void HideToTray()
    {
        try { ShowWindow(WindowNative.GetWindowHandle(this), SW_HIDE); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Tray.cs:185", __ex); }
        
        Services.MemoryTrimmer.TrimLater(1200);
    }

    private void ShowTrayHideHintOnce()
    {
        if (_settings.Current.TrayHideHintShown) return;

        _settings.Current.TrayHideHintShown = true;
        try { _settings.Save(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Tray.cs:195", __ex); }

        ShowBalloon("程序仍在后台运行",
            "点「×」是把窗口收进托盘，程序并没有退出。点托盘图标或桌面图标都可以重新打开主界面。",
            () => ShowFromTray());
    }

    public void ShowFromTray()
    {
        try
        {
            
            if (_placementDeferred)
            {
                _placementDeferred = false;
                ApplyPlacementCore();
            }

            var hwnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, SW_SHOW);
            if (_appWindow?.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized)
                p.Restore();
            Activate();
            SetForegroundWindow(hwnd);

            // 静默 / 自动更新后的托盘启动：用户第一次把主界面唤出来时，再补弹更新日志（2026-12-13）
            FlushPendingChangelogNow();
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("tray", ex, "从托盘叫回主窗口");
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_HIDE = 0;

    private const int SW_SHOW = 5;
}
