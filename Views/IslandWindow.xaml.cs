using System;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Overlay;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 灵动岛（v1.3 开发清单 17–19）：「常用工具」的一枚小胶囊，贴在屏幕的五个锚点之一。
/// 单击在完全不透明与 35% 之间切换；按住 1.25 秒展开工具栏（<see cref="OverlayToolbar"/>）。
/// 窗口壳层、仲裁、材质多走共享的 <see cref="OverlayWindowHost"/> / <see cref="OverlayArbiter"/>。
/// </summary>
public sealed partial class IslandWindow : Window
{
    private const double CapsuleWidthDip = 120;
    private const double CapsuleHeightDip = 34;
    private const double PanelWidthDip = 300;
    private const double DimOpacity = 0.35;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static IslandWindow? _current;

    private readonly LongPressGate _gate = new();
    private readonly DispatcherQueueTimer _hold;

    private AppWindow? _appWindow;
    private DisplayAreaWatcher? _watcher;
    private bool _expanded;
    private bool _dimmed;
    private bool _shown;

    /// <summary>仲裁里的那一条：岛展开时，仲裁器让我们收，就得收。</summary>
    private sealed class IslandOverlayEntry : IOverlayEntry
    {
        public OverlayKind Kind => OverlayKind.Island;

        public bool IsExpanded => _current?._expanded == true;

        public void CollapseFromArbiter()
        {
            try { _current?.Collapse(); }
            catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:52", ex); }
        }
    }

    private IslandWindow()
    {
        InitializeComponent();
        OverlayArbiter.Register(new IslandOverlayEntry());

        _hold = DispatcherQueue.CreateTimer();
        _hold.Interval = TimeSpan.FromMilliseconds(40);
        _hold.IsRepeating = true;
        _hold.Tick += (_, _) => OnHoldTick();

        _dimmed = App.Settings.Current.IslandDimmed;
        ApplyDim();

        Configure();
    }

    // ── 挂出 / 收起（跟着「Mercury 前瞻功能 → 灵动岛」开关走） ─────────

    public static void ApplySetting()
    {
        try
        {
            if (!FeatureGate.IsEnabled(FeatureGateKeys.Island))
            {
                CloseForExit();
                return;
            }

            if (_current is null) _current = new IslandWindow();
            _current.Present();
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "挂出灵动岛失败：" + ex.Message);
        }
    }

    public static void CloseForExit()
    {
        try { _current?.Close(); }
        catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:97", ex); }
        _current = null;
    }

    private void Present()
    {
        try
        {
            _dimmed = App.Settings.Current.IslandDimmed;
            ApplyDim();
            PlaceWindow();

            if (!_shown)
            {
                _shown = true;
                _appWindow?.Show();          // 只显示，不抢焦点
            }
            else
            {
                _appWindow?.Show();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "显示失败：" + ex.Message);
        }
    }

    private void Configure()
    {
        try
        {
            _appWindow = OverlayWindowHost.Attach(this);
            if (_appWindow is null) return;

            _appWindow.Title = "灵动岛";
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
                try { _hold.Stop(); } catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:146", ex); }
                try { _watcher?.Stop(); } catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:147", ex); }
                _watcher = null;
                OverlayArbiter.Unregister(OverlayKind.Island);
                if (ReferenceEquals(_current, this)) _current = null;
            };

            HookDisplay();
            ApplySize();
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "初始化失败：" + ex.Message);
        }
    }

    // ── 尺寸与位置 ────────────────────────────────────────────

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

    private RectInt32 WorkArea()
    {
        try
        {
            if (_appWindow is not null)
            {
                var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
                if (area is not null) return area.WorkArea;
            }
        }
        catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:186", ex); }
        return DisplayArea.Primary.WorkArea;
    }

    private void ApplySize()
    {
        if (_appWindow is null) return;
        try
        {
            var scale = Scale();
            var dipW = _expanded ? PanelWidthDip : CapsuleWidthDip;
            Layout.Width = dipW;

            double dipH;
            if (!_expanded)
            {
                dipH = CapsuleHeightDip;
            }
            else
            {
                Layout.Measure(new Size(dipW, double.PositiveInfinity));
                dipH = Math.Ceiling(Layout.DesiredSize.Height) + 2;
            }

            var w = (int)Math.Round(dipW * scale);
            var h = (int)Math.Round(dipH * scale);
            _appWindow.Resize(new SizeInt32(w, h));
            RefreshShape(w, h);
            PlaceWindow();
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "改尺寸失败：" + ex.Message);
        }
    }

    private void RefreshShape(int w, int h)
    {
        var radius = (int)Math.Round((_expanded ? 14 : CapsuleHeightDip / 2) * Scale());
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
        catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:229", ex); }
    }

    private void PlaceWindow()
    {
        if (_appWindow is null) return;
        try
        {
            var area = WorkArea();
            var size = _appWindow.Size;
            var anchor = IslandAnchors.Normalize(App.Settings.Current.IslandAnchor);
            var (x, y) = IslandAnchors.Place(anchor, area.X, area.Y, area.Width, area.Height, size.Width, size.Height);
            _appWindow.Move(new PointInt32(x, y));
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "定位失败：" + ex.Message);
        }
    }

    // ── 显示器变化（拔插屏 / 改分辨率） ───────────────────────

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
            AppLog.Warn("island", "显示器监听装不上：" + ex.Message);
        }
    }

    private void OnDisplayChanged()
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            try { PlaceWindow(); }
            catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:270", ex); }
        });
    }

    // ── 展开 / 收起 ───────────────────────────────────────────

    private void Expand()
    {
        if (_expanded) return;
        try
        {
            _expanded = true;
            OverlayArbiter.NotifyExpanded(OverlayKind.Island);

            OverlayToolbar.Fill(ToolbarHost, Collapse);
            Panel.Visibility = Visibility.Visible;
            ApplySize();
            AnimateExpand();
            Root.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "展开失败：" + ex.Message);
        }
    }

    private void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        try
        {
            Panel.Visibility = Visibility.Collapsed;
            Panel.RenderTransform = null;
            Panel.Opacity = 1;
            ApplySize();
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "收起失败：" + ex.Message);
        }
        OverlayArbiter.NotifyCollapsed(OverlayKind.Island);
    }

    private void AnimateExpand()
    {
        if (!Oobe.OobeMotion.AnimationsEnabled)
        {
            Panel.Opacity = 1;
            Panel.RenderTransform = null;
            return;
        }

        try
        {
            var scale = new ScaleTransform { ScaleX = 0.86, ScaleY = 0.86, CenterX = PanelWidthDip / 2, CenterY = 0 };
            Panel.RenderTransform = scale;
            Panel.Opacity = 0;

            var sb = new Storyboard();
            var sx = new DoubleAnimation
            {
                From = 0.86, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(240)),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.18 },
            };
            Storyboard.SetTarget(sx, scale);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            sb.Children.Add(sx);

            var sy = new DoubleAnimation
            {
                From = 0.86, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(240)),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.18 },
            };
            Storyboard.SetTarget(sy, scale);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            sb.Children.Add(sy);

            var fade = new DoubleAnimation { From = 0, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(160)) };
            Storyboard.SetTarget(fade, Panel);
            Storyboard.SetTargetProperty(fade, "Opacity");
            sb.Children.Add(fade);

            sb.Begin();
        }
        catch (Exception ex)
        {
            Panel.Opacity = 1;
            Panel.RenderTransform = null;
            AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:361", ex);
        }
    }

    // ── 单击变淡 / 长按展开 ───────────────────────────────────

    private void ApplyDim() => Capsule.Opacity = _dimmed ? DimOpacity : 1.0;

    private void ToggleDim()
    {
        _dimmed = !_dimmed;
        ApplyDim();
        App.Settings.Current.IslandDimmed = _dimmed;
        App.Settings.Save();
    }

    private void Capsule_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Root).Position;
        _gate.Down(p.X, p.Y);
        try { Capsule.CapturePointer(e.Pointer); } catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:379", ex); }

        _hold.Stop();
        _hold.Start();
    }

    private void Capsule_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Root).Position;
        if (!_gate.Move(p.X, p.Y)) _hold.Stop();
    }

    private void Capsule_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _hold.Stop();
        try { Capsule.ReleasePointerCapture(e.Pointer); } catch (Exception ex) { AppLog.Swallow("IslandWindow", "Views/IslandWindow.xaml.cs:393", ex); }

        if (_gate.Up())
        {
            if (_expanded) Collapse();
            else ToggleDim();
        }
        _gate.Cancel();
    }

    private void Capsule_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _hold.Stop();
        _gate.Cancel();
    }

    private void OnHoldTick()
    {
        if (_gate.Due())
        {
            _hold.Stop();
            Expand();
        }
    }

    // ── 右键：选锚点 ──────────────────────────────────────────

    private void Capsule_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        try
        {
            var current = IslandAnchors.Normalize(App.Settings.Current.IslandAnchor);
            var menu = new MenuFlyout();
            foreach (var anchor in IslandAnchors.All)
            {
                var item = new RadioMenuFlyoutItem
                {
                    Text = IslandAnchors.DisplayName(anchor),
                    IsChecked = anchor == current,
                };
                var picked = anchor;
                item.Click += (_, _) =>
                {
                    App.Settings.Current.IslandAnchor = picked;
                    App.Settings.Save();
                    PlaceWindow();
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(Capsule, e.GetPosition(Capsule));
        }
        catch (Exception ex)
        {
            AppLog.Warn("island", "位置菜单失败：" + ex.Message);
        }
    }

    // ── 键盘 ─────────────────────────────────────────────────

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                if (_expanded) { Collapse(); e.Handled = true; }
                break;

            case Windows.System.VirtualKey.Enter:
            case Windows.System.VirtualKey.Space:
                if (_expanded) Collapse(); else Expand();
                e.Handled = true;
                break;
        }
    }
}