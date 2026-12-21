using System;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Overlay;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 悬浮按钮（v1.3 开发清单 20–21）：可拖到桌面任意位置的一颗圆按钮。
/// 拖拽超过阈值才移动（不吸边、不自动隐藏，松手记位置）；没超过阈值的松手算单击，
/// 展开 / 收起和侧栏同一份数据的工具栏（<see cref="OverlayToolbar"/>）。
/// </summary>
public sealed partial class FloatingButtonWindow : Window
{
    private const double ButtonDip = 48;
    private const double PanelWidthDip = 300;
    private const double GapDip = 6;
    private const double DragSlopDip = 6;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static FloatingButtonWindow? _current;

    private AppWindow? _appWindow;
    private DisplayAreaWatcher? _watcher;

    private int _buttonX;
    private int _buttonY;
    private bool _placed;
    private bool _expanded;
    private bool _panelOnLeft;
    private bool _dragging;
    private Point _pressPoint;
    private PointInt32 _startWindow;

    private sealed class FloatingOverlayEntry : IOverlayEntry
    {
        public OverlayKind Kind => OverlayKind.FloatingButton;

        public bool IsExpanded => _current?._expanded == true;

        public void CollapseFromArbiter()
        {
            try { _current?.Collapse(); }
            catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:60", ex); }
        }
    }

    private FloatingButtonWindow()
    {
        InitializeComponent();
        OverlayArbiter.Register(new FloatingOverlayEntry());
        Configure();
    }

    // ── 挂出 / 收起（跟着「Mercury 前瞻功能 → 悬浮按钮」开关走） ────────

    public static void ApplySetting()
    {
        try
        {
            if (!FeatureGate.IsEnabled(FeatureGateKeys.FloatingButton))
            {
                CloseForExit();
                return;
            }

            if (_current is null) _current = new FloatingButtonWindow();
            _current.Present();
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "挂出悬浮按钮失败：" + ex.Message);
        }
    }

    public static void CloseForExit()
    {
        try { _current?.Close(); }
        catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:96", ex); }
        _current = null;
    }

    private void Present()
    {
        try
        {
            if (!_placed) LoadPosition();
            _appWindow?.Show();            // 只显示，不抢焦点
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "显示失败：" + ex.Message);
        }
    }

    private void Configure()
    {
        try
        {
            _appWindow = OverlayWindowHost.Attach(this);
            if (_appWindow is null) return;

            _appWindow.Title = "悬浮按钮";
            OverlayWindowHost.ApplyAcrylic(this);
            ThemeHost.Apply(Root, external: true);

            Root.ActualThemeChanged += (_, _) => RefreshShape();

            Activated += (_, args) =>
            {
                if (args.WindowActivationState == WindowActivationState.Deactivated
                    && _expanded && !OverlayToolbar.PopupOpen)
                    Collapse();
            };

            Closed += (_, _) =>
            {
                try { _watcher?.Stop(); } catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:137", ex); }
                _watcher = null;
                OverlayArbiter.Unregister(OverlayKind.FloatingButton);
                if (ReferenceEquals(_current, this)) _current = null;
            };

            HookDisplay();
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "初始化失败：" + ex.Message);
        }
    }

    // ── 位置 ─────────────────────────────────────────────────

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

    private static RectInt32 WorkAreaFor(int x, int y)
    {
        try
        {
            var area = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest);
            if (area is not null) return area.WorkArea;
        }
        catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:174", ex); }
        return DisplayArea.Primary.WorkArea;
    }

    private void LoadPosition()
    {
        var scale = Scale();
        var size = (int)Math.Round(ButtonDip * scale);
        var s = App.Settings.Current;

        if (s.FloatingButtonX == -99999 || s.FloatingButtonY == -99999)
        {
            // 还没放过：先待在主屏右下角
            var work = DisplayArea.Primary.WorkArea;
            var margin = (int)Math.Round(24 * scale);
            _buttonX = work.X + work.Width - size - margin;
            _buttonY = work.Y + work.Height - size - margin;
        }
        else
        {
            _buttonX = s.FloatingButtonX;
            _buttonY = s.FloatingButtonY;
        }

        // 显示器换了 / 分辨率变小了：夹回当前（最近的）那块屏的工作区，不能落在屏幕外摸不着
        var area = WorkAreaFor(_buttonX + size / 2, _buttonY + size / 2);
        (_buttonX, _buttonY) = IslandAnchors.Clamp(_buttonX, _buttonY, size, size, area.X, area.Y, area.Width, area.Height);

        _placed = true;
        SavePosition();
        ApplyCollapsedGeometry();
    }

    private void SavePosition()
    {
        var s = App.Settings.Current;
        if (s.FloatingButtonX == _buttonX && s.FloatingButtonY == _buttonY) return;
        s.FloatingButtonX = _buttonX;
        s.FloatingButtonY = _buttonY;
        App.Settings.Save();
    }

    private void ApplyCollapsedGeometry()
    {
        if (_appWindow is null) return;
        try
        {
            var scale = Scale();
            var b = (int)Math.Round(ButtonDip * scale);
            Grid.SetColumn(Panel, 0);
            Grid.SetColumn(Button, 1);

            _appWindow.Resize(new SizeInt32(b, b));
            RefreshShape(b, b);
            _appWindow.Move(new PointInt32(_buttonX, _buttonY));
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "收成按钮失败：" + ex.Message);
        }
    }

    private void ApplyExpandedGeometry()
    {
        if (_appWindow is null) return;
        try
        {
            var scale = Scale();
            var b = (int)Math.Round(ButtonDip * scale);
            var p = (int)Math.Round(PanelWidthDip * scale);
            var gap = (int)Math.Round(GapDip * scale);

            Panel.Measure(new Size(PanelWidthDip, double.PositiveInfinity));
            var panelDipH = Math.Ceiling(Panel.DesiredSize.Height) + 2;
            var h = (int)Math.Round(Math.Max(ButtonDip, panelDipH) * scale);

            var work = WorkAreaFor(_buttonX, _buttonY);
            _panelOnLeft = _buttonX - gap - p >= work.X;
            if (_panelOnLeft)
            {
                Grid.SetColumn(Panel, 0);
                Grid.SetColumn(Button, 1);
            }
            else
            {
                Grid.SetColumn(Button, 0);
                Grid.SetColumn(Panel, 1);
            }

            var w = p + gap + b;
            var x = _panelOnLeft ? _buttonX - gap - p : _buttonX;
            _appWindow.Resize(new SizeInt32(w, h));
            RefreshShape(w, h);
            _appWindow.Move(new PointInt32(x, _buttonY));
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "展开尺寸失败：" + ex.Message);
        }
    }

    private void RefreshShape(int w, int h)
    {
        var radius = (int)Math.Round((_expanded ? 18 : ButtonDip / 2) * Scale());
        OverlayWindowHost.ApplyWindowShape(this, w, h, radius, preferNativeRounded: false);
    }

    private void RefreshShape()
    {
        if (_appWindow is null) return;
        try
        {
            var size = _appWindow.Size;
            RefreshShape(size.Width, size.Height);
        }
        catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:290", ex); }
    }

    // ── 显示器变化 ────────────────────────────────────────────

    private void HookDisplay()
    {
        try
        {
            _watcher = DisplayArea.CreateWatcher();
            _watcher.Updated += (_, _) => OnDisplayChanged();
            _watcher.Added += (_, _) => OnDisplayChanged();
            _watcher.Removed += (_, _) => OnDisplayChanged();
            _watcher.Start();
        }
        catch (Exception ex)
        {
            AppLog.Warn("floating-button", "显示器监听装不上：" + ex.Message);
        }
    }

    private void OnDisplayChanged()
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            try
            {
                if (!_placed) return;
                var scale = Scale();
                var size = (int)Math.Round(ButtonDip * scale);
                var area = WorkAreaFor(_buttonX + size / 2, _buttonY + size / 2);
                var (x, y) = IslandAnchors.Clamp(_buttonX, _buttonY, size, size, area.X, area.Y, area.Width, area.Height);
                _buttonX = x;
                _buttonY = y;
                if (_expanded) ApplyExpandedGeometry(); else ApplyCollapsedGeometry();
            }
            catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:331", ex); }
        });
    }

    // ── 展开 / 收起 ───────────────────────────────────────────

    private void ToggleExpand()
    {
        if (_expanded) Collapse(); else Expand();
    }

    private void Expand()
    {
        if (_expanded) return;
        _expanded = true;
        OverlayArbiter.NotifyExpanded(OverlayKind.FloatingButton);

        OverlayToolbar.Fill(ToolbarHost, Collapse);
        Panel.Visibility = Visibility.Visible;
        ApplyExpandedGeometry();
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        Panel.Visibility = Visibility.Collapsed;
        ApplyCollapsedGeometry();
        OverlayArbiter.NotifyCollapsed(OverlayKind.FloatingButton);
    }

    // ── 拖拽 / 单击 ───────────────────────────────────────────

    private void Button_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_appWindow is null) return;

        _pressPoint = e.GetCurrentPoint(Root).Position;
        _startWindow = _appWindow.Position;
        _dragging = false;

        try { Button.CapturePointer(e.Pointer); } catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:384", ex); }
    }

    private void Button_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_appWindow is null) return;

        var pos = e.GetCurrentPoint(Root).Position;
        var scale = Scale();
        var dx = (int)Math.Round((pos.X - _pressPoint.X) * scale);
        var dy = (int)Math.Round((pos.Y - _pressPoint.Y) * scale);

        if (!_dragging)
        {
            var slop = (int)Math.Round(DragSlopDip * scale);
            if (Math.Abs(dx) <= slop && Math.Abs(dy) <= slop) return;
            _dragging = true;
        }

        _appWindow.Move(new PointInt32(_startWindow.X + dx, _startWindow.Y + dy));
    }

    private void Button_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        try { Button.ReleasePointerCapture(e.Pointer); } catch (Exception ex) { AppLog.Swallow("FloatingButtonWindow", "Views/FloatingButtonWindow.xaml.cs:407", ex); }

        if (!_dragging)
        {
            ToggleExpand();
            return;
        }

        _dragging = false;
        if (_appWindow is null) return;

        // 拖完：按钮的新位置 = 窗口位置 + 按钮在窗口里的列偏移；夹回可见工作区再存
        var scale = Scale();
        var b = (int)Math.Round(ButtonDip * scale);
        var p = (int)Math.Round(PanelWidthDip * scale);
        var gap = (int)Math.Round(GapDip * scale);
        var win = _appWindow.Position;
        _buttonX = win.X + (_expanded && _panelOnLeft ? p + gap : 0);
        _buttonY = win.Y;

        var area = WorkAreaFor(_buttonX + b / 2, _buttonY + b / 2);
        (_buttonX, _buttonY) = IslandAnchors.Clamp(_buttonX, _buttonY, b, b, area.X, area.Y, area.Width, area.Height);
        SavePosition();

        if (_expanded) ApplyExpandedGeometry(); else ApplyCollapsedGeometry();
    }

    private void Button_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
    }
}