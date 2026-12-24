using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Pages;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 更新日志窗 —— 独立 AppWindow（2026-12-13）。
///
/// <para>
/// dv1.3 表2-6：原更新日志是应用内导航页，「不引人注目」，改为专门窗口。
/// 外壳照 <see cref="LegalWindow"/> 的文档窗写法，内容仍是 <see cref="ChangelogPage"/>
/// （左版本列表 / 右文档式正文），本窗只负责外壳与单例生命周期。
/// </para>
///
/// <para>
/// ⚠️ 单例：重复点「更新日志」只把已开的窗调到前面，不再叠第二扇。
/// ⚠️ 关掉 = 真销毁：日志窗没有「留着复用」的价值，真关掉最省事，也免得退出链路上
///    有没关掉的窗口把进程吊住（与条款窗同一口径）。
/// ⚠️ 留在任务栏 / Alt+Tab：用户可能一边看日志一边操作应用。
/// </para>
/// </summary>
public sealed partial class ChangelogWindow : Window
{
    private const int DefaultWidthDip = 980;
    private const int DefaultHeightDip = 700;

    private static ChangelogWindow? _instance;

    private AppWindow? _appWindow;

    private ChangelogWindow()
    {
        InitializeComponent();
        ContentFrame.Navigate(typeof(ChangelogPage));
        Configure();
    }

    // ── 对外 ─────────────────────────────────────────────────────────────

    /// <summary>摊开这扇窗；已经开着就把它调到前面。</summary>
    public static void Show()
    {
        try
        {
            _instance ??= new ChangelogWindow();
            _instance.BringUp();
        }
        catch (Exception ex)
        {
            AppLog.Warning("changelog", "打开更新日志窗口失败：" + ex.Message);
        }
    }

    /// <summary>当前更新日志窗的句柄；没开着就是 Zero（供「版本与更新」窗做 owner）。</summary>
    public static IntPtr Handle
    {
        get
        {
            try { return _instance is null ? IntPtr.Zero : WindowNative.GetWindowHandle(_instance); }
            catch { return IntPtr.Zero; }
        }
    }

    /// <summary>退出应用时真正销毁（见 <see cref="MainWindow"/> 的退出链路）。</summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ChangelogWindow", "Views/ChangelogWindow.xaml.cs:67", __ex); }
        AppLog.Info("exit", "更新日志窗口实例已请求 Close");
    }

    // ── 窗口本身 ─────────────────────────────────────────────────────────

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "更新日志";

            if (_appWindow.Presenter is OverlappedPresenter p)
            {
                // 2026-12-24 定：置顶显示，标题栏只留关闭按钮（不要还原 / 最大化、最小化）。
                // 仍允许拖边缩放：左侧导航会在窗体过窄时自动收起（见 ChangelogPage.LayoutRoot_SizeChanged）。
                p.IsResizable = true;
                p.IsMaximizable = false;
                p.IsMinimizable = false;
                p.IsAlwaysOnTop = true;
            }

            ModernWindow.ApplyTitleBar(this, TitleBarHost, Root);
            BackdropHost.Apply(this, Root, App.Settings.Current.Backdrop);
            ThemeHost.Apply(Root);

            ApplySize();
            CenterOnScreen();

            Closed += (_, _) => { _instance = null; };
        }
        catch (Exception ex)
        {
            AppLog.Warning("changelog", "更新日志窗口初始化失败：" + ex.Message);
        }
    }

    /// <summary>按逻辑像素（dip）定客户区大小，并夹进当前屏幕（小屏上别长出屏幕外）。</summary>
    private void ApplySize()
    {
        if (_appWindow is null) return;
        try
        {
            var scale = Scale();
            var work = DisplayArea.Primary.WorkArea;

            var maxW = work.Width / scale - 40;
            var maxH = work.Height / scale - 60;

            var w = Math.Clamp(DefaultWidthDip, 720, Math.Max(720, maxW));
            var h = Math.Clamp(DefaultHeightDip, 480, Math.Max(480, maxH));

            _appWindow.ResizeClient(new SizeInt32(
                (int)Math.Round(w * scale), (int)Math.Round(h * scale)));
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "更新日志窗尺寸设置失败：" + ex.Message);
        }
    }

    private void CenterOnScreen()
    {
        if (_appWindow is null) return;
        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var size = _appWindow.Size;
            _appWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - size.Width) / 2),
                work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "更新日志窗定位失败：" + ex.Message);
        }
    }

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    private void BringUp()
    {
        try
        {
            Activate();
            var hwnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, SW_SHOW);
            SetForegroundWindow(hwnd);
        }
        catch (Exception ex)
        {
            AppLog.Exception("changelog", ex, "唤醒更新日志窗");
        }
    }

    private const int SW_SHOW = 5;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
