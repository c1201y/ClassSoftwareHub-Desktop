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
public sealed partial class ToolPaletteWindow : Window
{

    private const int PaletteWidthDip = 400;      // 客户区逻辑像素（dip）

    private const int PaletteHeightDip = 360;

    /// <summary>位置记忆的版本号。改了默认位置算法就 +1：老版本存的坐标会被忽略，重新按新默认摆一次。</summary>
    private const int PositionVersion = 2;

    private static ToolPaletteWindow? _instance;

    private AppWindow? _appWindow;

    private string _tool = "pick-number";

    private bool _shownOnce;

    private bool _visible;

    private bool _syncingPivot;                         // 代码拨选中时别让它反过来再切一遍

    private bool _pivotLoaded;                          // SelectorBar 加载完（自动选第一项那一下已过去）才放行用户点击

    private int _fadeEpoch;                              // 淡入/淡出的代次：淡出播完别回头把刚显示的窗藏掉

    public bool IsVisible => _visible;

    private ToolPaletteWindow()
    {
        InitializeComponent();
        Configure();

        // SelectorBar 在 Loaded 时会自动选中第一项、把 _tool 冲回 pick-number，
        // 所以 ShowTool 指定的工具要等加载完再按 _tool 拨回（照 MiniPickNumber 的处理）。
        ToolPivot.Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _pivotLoaded = true;
            SyncPivotToTool();
        });
    }

    /// <summary>标题栏那颗按钮：当前这个工具在主界面里的完整页面（全屏时钟没有页面，直接开全屏）。</summary>
    private void OpenPage_Click(object sender, RoutedEventArgs e)
    {
        switch (_tool)
        {
            case "timer":
            case "stopwatch":
                HidePalette();
                App.MainWindow?.OpenToolSettings(typeof(Pages.Tools.TimerToolPage));
                break;

            case "clock":
                HidePalette();   // 全屏前面不能挡着浮窗（照 MiniClock 全屏的做法）
                try { ClockFullscreenWindow.Show(null, Root.ActualTheme == ElementTheme.Dark); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:83", __ex); }
                break;

            default:             // 随机抽号
                HidePalette();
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
        try { w?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:119", __ex); }
        Core.AppLog.Info("exit", "浮窗实例已请求 Close");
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
        try
        {
            Core.AppLog.Info("palette", message);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:138", __ex); }
    }

    private void ShowPalette(string? toolId)
    {
        if (!string.IsNullOrWhiteSpace(toolId)) _tool = toolId!;
        SelectPane(_tool, reload: true);

        // 淡入：先压透明再露脸，然后淡到不透明（系统 Flyout 那种"浮现"而不是"啪"一下）。
        // ⚠️ 压透明必须在 ShowWindow/Activate **之前**：否则先闪一帧满不透明，再被我压 0 重淡，等于闪了一下。
        _fadeEpoch++;                            // 作废还在跑的淡出（别让它回头把窗藏掉）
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
            Core.AppLog.Exception("palette", ex, "显示工具浮窗");
        }

        _visible = true;
        try { Root.Focus(FocusState.Programmatic); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:175", __ex); }     // Esc 收起

        FlyoutFade.In(Root, 150);

        // 里面的表该走的走起来
        try { ClockView.Resume(); TimerView.Resume(); StopwatchView.Resume(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:180", __ex); }
    }

    /// <summary>
    /// 收起来 = 藏到托盘（托盘里那个"常用工具"图标一直在，点一下就回来）。
    /// </summary>
    private void Collapse()
    {
        if (!_visible) return;
        _visible = false;
        SavePosition();

        // 收起 = 没人看：停掉里面的表，顺手把内存还给系统
        try { ClockView.Pause(); TimerView.Pause(); StopwatchView.Pause(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolPaletteWindow", "Views/ToolPaletteWindow.xaml.cs:193", __ex); }

        // 先淡出，播完再藏 —— 别"啪"一下消失（系统 Flyout 收起也是淡出）
        var epoch = ++_fadeEpoch;
        FlyoutFade.Out(Root, 150, () =>
        {
            if (epoch != _fadeEpoch) return;             // 淡出期间又点开了：别把刚显示的窗藏掉
            try { ShowWindow(WindowNative.GetWindowHandle(this), SW_HIDE); }
            catch (Exception ex) { Core.AppLog.Warn("palette", "收起工具浮窗失败：" + ex.Message); }

            MemoryTrimmer.Trim();
        });
    }

    // ── 四个工具的切换 ───────────────────────────────────────

    /// <summary>
    /// 切到某个工具：把 Pivot 选中项对过去（Pivot 自己会滚到可见）再放内容。
    /// ⚠️ 切换时要把 _syncing 置起来：Pivot 的选中变化会反过来触发 SelectionChanged，
    ///    不挡住就会跟着再跑一遍 SelectPane（存档会被多写一次）。
    /// </summary>
    private void SelectPane(string tool, bool reload)
    {
        PanePick.Visibility = tool == "pick-number" ? Visibility.Visible : Visibility.Collapsed;
        PaneTimer.Visibility = tool == "timer" ? Visibility.Visible : Visibility.Collapsed;
        PaneStopwatch.Visibility = tool == "stopwatch" ? Visibility.Visible : Visibility.Collapsed;
        PaneClock.Visibility = tool == "clock" ? Visibility.Visible : Visibility.Collapsed;

        // 只记内存不落盘：切一次页写一遍设置文件是切换卡顿的一半原因；存档统一在收起时落
        App.Settings.Current.PaletteTool = tool;

        if (reload && tool == "pick-number") PickView.Reload();

        SyncPivotToTool();
    }

    /// <summary>按 _tool 把 SelectorBar 的选中项拨过去（代码切页时用；用户点击时不用调）。</summary>
    private void SyncPivotToTool()
    {
        var item = _tool switch
        {
            "pick-number" => PivotPick,
            "timer" => PivotTimer,
            "stopwatch" => PivotStopwatch,
            _ => PivotClock,
        };

        // ⚠️ 必须转成 SelectorBarItem 再比：SelectedItem 是 object，直接 `!=` 会走引用比较（CS0252）
        var current = ToolPivot.SelectedItem as SelectorBarItem;
        if (current != item)
        {
            _syncingPivot = true;
            try { ToolPivot.SelectedItem = item; }
            finally { _syncingPivot = false; }
        }
    }

    private void ToolPivot_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingPivot || !_pivotLoaded) return;   // 加载前（含自动选第一项那一下）别把 _tool 冲掉
        if (ToolPivot.SelectedItem is not SelectorBarItem item) return;
        if (item.Tag is not string tag || tag == _tool) return;

        _tool = tag;
        SelectPane(tag, reload: true);
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) HidePalette();
    }

}
