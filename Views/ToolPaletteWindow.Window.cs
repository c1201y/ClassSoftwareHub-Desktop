using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
/// 常用工具窗口：**标准窗口**（系统标题栏 + 原生边框），里面塞四个简版工具
/// （随机抽号 / 课堂计时 / 秒表计时 / 全屏时钟）。不需要开主界面，从托盘就能点出来。
///
/// ⚠️ 2026-09-24 改版：以前是"无边框浮窗"（自己画拖动、自己去 DWM 白边），
///    自绘那套在触屏上拖不动、边框还有毛病 → 干脆退回**标准窗口**：
///    拖动/触屏拖动/阴影/圆角全交给 Windows，我们只管"不进任务栏、不能最大化、不能最小化"。
///
/// 用法：<c>ToolPaletteWindow.ShowTool("timer")</c> / <c>HidePalette()</c> / <c>TogglePalette()</c>。
/// </summary>
public sealed partial class ToolPaletteWindow
{

    // ── 窗口本身 ─────────────────────────────────────────────

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "常用工具";
            _appWindow.IsShownInSwitchers = false;          // 不进任务栏、不进 Alt+Tab（入口是**托盘上它自己的图标**）

            if (_appWindow.Presenter is OverlappedPresenter p)
            {
                p.SetBorderAndTitleBar(true, true);         // 框架留着（拖动/阴影/圆角靠系统），标题栏内容我们自己画
                p.IsResizable = false;
                p.IsMaximizable = false;                    // 不能最大化 → 也没法全屏
                p.IsMinimizable = false;                    // 不能最小化
                p.IsAlwaysOnTop = App.Settings.Current.PaletteOnTop;
            }

            UseToolWindowExStyle(hwnd);                     // 不进任务栏（靠 WS_EX_TOOLWINDOW）
            ConfigureTitleBar();

            // 系统背景：浮窗**优先亚克力**（小浮窗用云母会把字糊在壁纸上，读不清），用户选"纯色"就纯色
            var want = App.Settings.Current.Backdrop;
            BackdropHost.Apply(this, Root,
                string.Equals(want, "mica", StringComparison.OrdinalIgnoreCase) ? "acrylic" : want);

            Root.ActualThemeChanged += (_, _) => { UpdateCaptionButtonColors(); };   // 换主题时系统按钮颜色跟着变
            ThemeHost.Apply(Root, external: true);          // 悬浮窗看「桌面悬浮窗单独设置外观」
            ResizeClientDip(PaletteWidthDip, PaletteHeightDip);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("palette", ex, "初始化工具浮窗");
        }

        ApplyPosition();

        Core.AppLog.Info("exit", "浮窗实例已建");
        Closed += (_, _) => Core.AppLog.Info("exit", "浮窗 Closed");
        if (_appWindow is not null)
        {
            // 关掉 = 收起来，别真销毁。
            // ⛔ 但**应用正在退出时必须放行**：WinUI 的 Application.Exit() 逐个关窗，撞上被取消的关闭
            //    会中止整条退出流程 → 只要本窗开着，托盘「退出」后进程就会赖在任务管理器里不走
            //    （2026-10-04 实测复现）。App.IsExiting 由 MainWindow.ExitApp / 主窗真的关闭时置位。
            _appWindow.Closing += (_, args) =>
            {
                Core.AppLog.Info("exit", $"浮窗 Closing: IsExiting={App.IsExiting}");
                if (App.IsExiting) return;
                args.Cancel = true;
                Core.AppLog.Info("exit", "浮窗 Closing -> 取消（收起来）");
                HidePalette();
            };
        }
    }

    /// <summary>自绘标题栏：外观我们自己的（不是系统那根），拖动还是系统管（含触屏）。</summary>
    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (_appWindow is null) return;
        try
        {
            var bar = _appWindow.TitleBar;
            bar.ExtendsContentIntoTitleBar = true;
            bar.PreferredHeightOption = TitleBarHeightOption.Standard;   // 32px，跟 AppTitleBar 一样高
            bar.ButtonBackgroundColor = Colors.Transparent;              // 按钮底透明，跟面板底色融为一体
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("palette", "标题栏定制不可用：" + ex.Message);
        }

        UpdateCaptionButtonColors();

        // ⚠️ 上面那句 ExtendsContentIntoTitleBar 会把窗口圆角偏好按回 Default —— 实测在 Win11 上
        //    渲染出来是**直角**，跟"圆角交给系统"的设计意图正好相反。必须显式要一次 ROUND。
        Core.WindowChrome.SetRounded(WindowNative.GetWindowHandle(this), rounded: true);
    }

    /// <summary>右上角系统按钮的配色跟着深浅色走（照搬主窗口那套）。</summary>
    private void UpdateCaptionButtonColors()
    {
        if (_appWindow is null) return;
        var dark = Root.ActualTheme == ElementTheme.Dark;
        try
        {
            var bar = _appWindow.TitleBar;
            bar.ButtonForegroundColor = dark ? Colors.White : Windows.UI.Color.FromArgb(255, 30, 30, 30);
            bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
            bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(26, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);
            bar.ButtonPressedForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 200, 200, 200) : Windows.UI.Color.FromArgb(255, 90, 90, 90);
            bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(160, 255, 255, 255) : Windows.UI.Color.FromArgb(140, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(40, 255, 255, 255) : Windows.UI.Color.FromArgb(30, 0, 0, 0);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.Window.cs:131", __ex); }
    }

    /// <summary>加上 WS_EX_TOOLWINDOW：窗口不出现在任务栏上（入口是托盘里的图标）。</summary>
    private static void UseToolWindowExStyle(IntPtr hwnd)
    {
        try
        {
            var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex | WsExToolWindow));
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("palette", "工具窗口样式设置失败（多加一个 WS_EX_TOOLWINDOW 而已，不致命）：" + ex.Message);
        }
    }

    private const int GwlExStyle = -20;

    private const int WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    /// <summary>
    /// 按逻辑像素（dip）定**客户区**大小：AppWindow 这套 API 吃的是物理像素，
    /// 所以先乘一遍 DPI 缩放；客户区之外的标题栏/边框由系统自己加，不含在这两个数里。
    /// </summary>
    private void ResizeClientDip(int dipWidth, int dipHeight)
    {
        if (_appWindow is null) return;
        var scale = Scale();
        var wantW = (int)Math.Round(dipWidth * scale);
        var wantH = (int)Math.Round(dipHeight * scale);

        try
        {
            _appWindow.ResizeClient(new SizeInt32(wantW, wantH));
            return;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("palette", "ResizeClient 不可用，退回 Resize：" + ex.Message);
        }

        // 兜底：粗估标题栏 + 边框（约 40 dip 高、16 dip 宽），宁可大一点
        try { _appWindow.Resize(new SizeInt32(wantW + (int)Math.Round(16 * scale), wantH + (int)Math.Round(40 * scale))); }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.Window.cs:194", __ex); }
    }

    /// <summary>
    /// 位置：用户动过就用他放的（并保证还在屏幕里）；没动过就摆**屏幕正中间**。
    /// ⚠️ 老版本存在右下角的旧坐标会在 PositionVersion 升级后被忽略一次，重新居中。
    /// </summary>
    private void ApplyPosition()
    {
        if (_appWindow is null) return;
        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var size = _appWindow.Size;
            var s = App.Settings.Current;

            var hasSaved = s.PalettePosVersion >= PositionVersion && s.PaletteX > -10000 && s.PaletteY > -10000;

            int x, y;
            if (hasSaved)
            {
                x = Math.Clamp(s.PaletteX, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
                y = Math.Clamp(s.PaletteY, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));
            }
            else
            {
                x = work.X + (work.Width - size.Width) / 2;
                y = work.Y + (work.Height - size.Height) / 2;
            }

            // Move 同样是物理像素；迭代几次是为了兜住"换算/贴边被系统挪"的情况，正常一遍就到位
            var target = new PointInt32(x, y);
            for (var i = 0; i < 4; i++)
            {
                _appWindow.Move(target);
                var now = _appWindow.Position;
                var dx = x - now.X;
                var dy = y - now.Y;
                if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2) break;
                target = new PointInt32(target.X + dx, target.Y + dy);
            }

            var actual = _appWindow.Position;
            Log($"几何：请求 {x},{y} 尺寸 {size.Width}x{size.Height} → 实际 {actual.X},{actual.Y}（scale={Scale():0.##}，用存档={hasSaved}）");
        }
        catch (Exception ex)
        {
            Log("定位失败: " + ex.Message);
        }
    }

    /// <summary>收起之前把当前位置记住（用户是用系统标题栏拖的，所以直接读实测位置）。</summary>
    private void SavePosition()
    {
        if (_appWindow is not { } app) return;
        try
        {
            var pos = app.Position;
            App.Settings.Current.PaletteX = pos.X;
            App.Settings.Current.PaletteY = pos.Y;
            App.Settings.Current.PalettePosVersion = PositionVersion;
            App.Settings.Save();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.Window.cs:257", __ex); }
    }

    private const int SW_HIDE = 0;

    private const int SW_SHOW = 5;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
