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
/// 常用工具窗口（2026-12-27 大改版）：760×520 标准窗口，左侧 Rail 导轨菜单
/// （随机抽号 / 课堂计时 / 秒表计时 / 全屏时钟 + 底部固定「关于」）。
/// 右上角统一「返回应用界面」；倒计时与秒表的状态在主界面与本窗口之间共用，切换不断表。
///
/// 用法：<c>ToolPaletteWindow.ShowTool("timer")</c> / <c>HidePalette()</c> / <c>TogglePalette()</c>。
/// </summary>
public sealed partial class ToolPaletteWindow : Window
{
    private const int PaletteWidthDip = 760;      // 客户区逻辑像素（dip）
    private const int PaletteHeightDip = 520;

    /// <summary>位置记忆的版本号。改了默认位置算法或窗口尺寸就 +1：老坐标会被忽略，重新按新默认摆一次。</summary>
    private const int PositionVersion = 3;

    private static ToolPaletteWindow? _instance;

    private AppWindow? _appWindow;

    private string _tool = "pick-number";

    private bool _shownOnce;

    private bool _visible;

    private bool _syncingRail;

    private int _fadeEpoch;

    public bool IsVisible => _visible;

    private ToolPaletteWindow()
    {
        InitializeComponent();
        Configure();

        // NavigationView 在 Loaded 时可能自动选中第一项，把 ShowTool 指定的工具冲回 pick-number，
        // 所以等加载完再按 _tool 拨回。
        RailNav.Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, SyncRailToTool);
    }

    /// <summary>右上角「返回应用界面」：打开当前工具在主界面里的完整配置页。</summary>
    private void OpenPage_Click(object sender, RoutedEventArgs e)
    {
        HidePalette();
        switch (_tool)
        {
            case "timer":
            case "stopwatch":
                App.MainWindow?.OpenToolSettings(typeof(Pages.Tools.TimerToolPage));
                break;

            case "clock":
                App.MainWindow?.OpenToolSettings(typeof(Pages.Tools.ClockToolPage));
                break;

            default:
                App.MainWindow?.OpenToolSettings(typeof(Pages.Tools.PickNumberToolPage));
                break;
        }
    }

    // ── 对外入口 ─────────────────────────────────────────────

    /// <summary>显示工具窗口；<paramref name="toolId"/> 非空就切到那个工具。</summary>
    public static void ShowTool(string? toolId = null)
    {
        var win = _instance ??= new ToolPaletteWindow();
        win.ShowPalette(toolId);
    }

    public static void HidePalette() => _instance?.Collapse();

    public static void TogglePalette()
    {
        if (_instance is { _visible: true }) _instance.Collapse();
        else ShowTool();
    }

    /// <summary>
    /// 退出应用时**真正销毁**实例 —— 和平时"关掉=收起来"（<see cref="HidePalette"/>）是两回事。
    /// ⛔ 为什么必须有：Application.Exit() 在 WinUI 3 里会漏窗口，浮窗没被关掉就会把消息循环撑住、
    ///    让进程留在任务管理器里（2026-10-04 实测，见 MainWindow.ExitApp 的注释）。
    /// </summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch (Exception __ex) { AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:117", __ex); }
        AppLog.Info("exit", "浮窗实例已请求 Close");
    }

    public static bool IsPaletteVisible => _instance is { _visible: true };

    /// <summary>窗口置顶开关变了之后同步一下。</summary>
    public static void ApplyOnTopSetting()
    {
        if (_instance?._appWindow?.Presenter is OverlappedPresenter p)
            p.IsAlwaysOnTop = App.Settings.Current.PaletteOnTop;
    }

    private static void Log(string message)
    {
        try { AppLog.Info("palette", message); }
        catch (Exception __ex) { AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:131", __ex); }
    }

    private void ShowPalette(string? toolId)
    {
        if (!string.IsNullOrWhiteSpace(toolId)) _tool = toolId!;
        SelectPane(_tool, reload: true);

        // 淡入：先压透明再露脸，然后淡到不透明（系统 Flyout 那种"浮现"而不是"啪"一下）。
        _fadeEpoch++;
        FlyoutFade.Prepare(Root);

        try
        {
            if (_appWindow?.Presenter is OverlappedPresenter p)
                p.IsAlwaysOnTop = App.Settings.Current.PaletteOnTop;

            var hwnd = WindowNative.GetWindowHandle(this);
            if (!_shownOnce)
            {
                _shownOnce = true;
                Activate();
            }
            else
            {
                ShowWindow(hwnd, SW_SHOW);
                SetForegroundWindow(hwnd);
                Activate();
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("palette", ex, "显示工具浮窗");
        }

        _visible = true;
        try { Root.Focus(FocusState.Programmatic); } catch (Exception __ex) { AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:165", __ex); }

        FlyoutFade.In(Root, 150);

        // 里面的显示刷新走起来（全局计时/秒表本来就没停，这里只补本地刷新）
        try { ClockView.Resume(); TimerView.Resume(); StopwatchView.Resume(); }
        catch (Exception __ex) { AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:171", __ex); }
    }

    /// <summary>收起来 = 藏到托盘（倒计时/秒表不停，继续在全局服务里走）。</summary>
    private void Collapse()
    {
        if (!_visible) return;
        _visible = false;
        SavePosition();

        // 停掉本地显示刷新，省电；全局计时状态原样留着
        try { ClockView.Pause(); TimerView.Pause(); StopwatchView.Pause(); }
        catch (Exception __ex) { AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:185", __ex); }

        var epoch = ++_fadeEpoch;
        FlyoutFade.Out(Root, 150, () =>
        {
            if (epoch != _fadeEpoch) return;
            try { ShowWindow(WindowNative.GetWindowHandle(this), SW_HIDE); }
            catch (Exception ex) { AppLog.Warn("palette", "收起工具浮窗失败：" + ex.Message); }

            MemoryTrimmer.Trim();
        });
    }

    // ── 四个工具的切换 ───────────────────────────────────────

    private void SelectPane(string tool, bool reload)
    {
        PanePick.Visibility = tool == "pick-number" ? Visibility.Visible : Visibility.Collapsed;
        PaneTimer.Visibility = tool == "timer" ? Visibility.Visible : Visibility.Collapsed;
        PaneStopwatch.Visibility = tool == "stopwatch" ? Visibility.Visible : Visibility.Collapsed;
        PaneClock.Visibility = tool == "clock" ? Visibility.Visible : Visibility.Collapsed;

        HeaderTitle.Text = tool switch
        {
            "timer" => "课堂计时",
            "stopwatch" => "秒表计时",
            "clock" => "全屏时钟",
            _ => "随机抽号",
        };

        // 只记内存不落盘：切一次页写一遍设置文件是切换卡顿的一半原因；存档统一在收起时落
        App.Settings.Current.PaletteTool = tool;

        if (reload && tool == "pick-number") PickView.Reload();
        if (reload && tool == "clock") ClockView.Reload();

        SyncRailToTool();
    }

    private void SyncRailToTool()
    {
        var item = _tool switch
        {
            "pick-number" => RailPick,
            "timer" => RailTimer,
            "stopwatch" => RailStopwatch,
            _ => RailClock,
        };

        if (!ReferenceEquals(RailNav.SelectedItem, item))
        {
            _syncingRail = true;
            try { RailNav.SelectedItem = item; }
            finally { _syncingRail = false; }
        }
    }

    private void RailNav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked) return;
        if (args.InvokedItemContainer?.Tag is not string tag) return;

        if (tag == "about")
        {
            HidePalette();
            App.MainWindow?.OpenAbout();
            return;
        }

        if (_syncingRail || tag == _tool) return;
        _tool = tag;
        SelectPane(tag, reload: true);
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) HidePalette();
    }

}
