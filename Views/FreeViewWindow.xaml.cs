using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 自由视角（2026-11-28）。讲台桌较高时前排学生只看得到大屏上半截，
/// 用它把当前画面抓成一张可缩放拖动的图临时放大局部，讲完按 Esc 退出。
///
/// <para>
/// 套路照 <see cref="SnipOverlayWindow"/>：**先抓屏、再建窗** —— 窗口铺上去的那一帧与之前的画面逐像素一致，
/// 接着内容缩到 0.88 露出黑底，看上去就是"屏幕自己缩了一下"。⛔ 别改成先建透明窗再实时抓，
/// 覆盖层会把自己照进图里，一堆坑没收益。
/// </para>
/// <para>
/// 缩放平移的数学：内容坐标 u 与屏幕坐标 P 的关系是 <c>P = C + t + s·(u − C)</c>
/// （C 为视口中心，t 为平移、s 为缩放）。以指针为中心缩放时保持指针下的内容点不动，
/// 反解出 <c>t′ = P − C − (s′/s)·(P − C − t)</c>。
/// ⛔ 平移**不夹边界**、缩小**不设下限**（只留 0.05 防归零）—— Nick 2026-11-28 明确要"随意拖"，
/// 拖出屏幕露出黑底是允许的，复位靠双击。
/// </para>
/// <para>
/// ⚠️ 方法名 <c>Show</c> 是约定：<c>ToolSidebarWindow</c> 打开「独立窗口」类模块时按名字反射调用
/// （见 <c>Data/SidebarModule.WindowType</c>），改名会静默失效。
/// </para>
/// </summary>
public sealed partial class FreeViewWindow : Window
{
    /// <summary>等侧边栏边条自己收起来，别把它照进图里（与截屏一致，240ms）。</summary>
    private const int SidebarSettleMs = 240;

    /// <summary>开场总时长：缩小 450 + 流光 650 + 收尾，900ms 内全部落定。</summary>
    private const int IntroMs = 900;

    private const int ShrinkMs = 450;
    private const int GlowSweepMs = 650;
    private const int GlowFadeStartMs = 560;
    private const int GlowFadeMs = 320;
    private const int FadeInStartMs = 500;
    private const int FadeInMs = 280;

    /// <summary>缩小后的静止比例。留一圈黑底，才看得出"这是一张可动的图"。</summary>
    private const double RestScale = 0.88;

    /// <summary>缩放下限只防数学上归零，实际等于不设限（Nick 2026-11-28：拖动与缩小都不许夹）。</summary>
    private const double MinScale = 0.05;

    private const double MaxScale = 6.0;

    private const int HintHideMs = 4500;

    private static FreeViewWindow? _instance;
    private static bool _starting;

    private AppWindow? _appWindow;
    private DispatcherQueueTimer? _hintTimer;

    private double _scale = 1;
    private double _tx;
    private double _ty;

    private bool _interactive;
    private bool _animating;
    private long _animStartMs;

    private readonly LinearGradientBrush _brushH = MakeEdgeBrush(horizontal: true);
    private readonly LinearGradientBrush _brushV = MakeEdgeBrush(horizontal: false);
    private readonly LinearGradientBrush _brushH2 = MakeEdgeBrush(horizontal: true);
    private readonly LinearGradientBrush _brushV2 = MakeEdgeBrush(horizontal: false);

    // 拖动 / 双指缩放
    private uint? _dragPointer;
    private Point _lastPoint;
    private readonly Dictionary<uint, Point> _touches = new();
    private double _pinchDist0;
    private double _pinchScale0;
    private double _pinchTx0;
    private double _pinchTy0;
    private Point _pinchMid0;

    // 双击复位（自己判，不依赖 DoubleTapped —— 指针事件已处理，手势不一定还会来）
    private long _lastClickMs;
    private Point _lastClickPos;

    private FreeViewWindow()
    {
        InitializeComponent();

        GlowTop.Fill = _brushH;
        GlowTopSoft.Fill = _brushH;
        GlowBottom.Fill = _brushH2;
        GlowBottomSoft.Fill = _brushH2;
        GlowLeft.Fill = _brushV;
        GlowLeftSoft.Fill = _brushV;
        GlowRight.Fill = _brushV2;
        GlowRightSoft.Fill = _brushV2;

        Root.KeyDown += Root_KeyDown;
        Root.RightTapped += (_, _) => Close();

        Closed += (_, _) =>
        {
            StopIntro();
            try { _hintTimer?.Stop(); } catch { }

            if (ReferenceEquals(_instance, this)) _instance = null;
            AppLog.Info("window", "窗口已关闭｜窗口=自由视角");
        };
    }

    /// <summary>侧边栏唤出。已经开着就调到前面，不重复建窗。</summary>
    public static void Show()
    {
        if (_instance is not null)
        {
            try { _instance.Activate(); } catch { }
            return;
        }
        _ = BeginAsync();
    }

    /// <summary>退出应用时真正销毁（由 MainWindow 的退出链路调用；没开过就什么都不做）。</summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch { }
    }

    private static async Task BeginAsync()
    {
        if (_starting || _instance is not null) return;
        _starting = true;
        try
        {
            if (SidebarSettleMs > 0) await Task.Delay(SidebarSettleMs);

            var bounds = ActiveDisplayBounds();

            var frame = ScreenCapture.Grab(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            if (frame is null)
            {
                AppLog.Warn("freeview", "抓屏失败，自由视角不打开");
                return;
            }

            var bmp = ScreenCapture.ToBmp(frame);
            var image = bmp is null ? null : await ScreenCapture.ToImageAsync(bmp);
            if (image is null)
            {
                AppLog.Warn("freeview", "截屏转图失败，自由视角不打开");
                return;
            }

            var w = new FreeViewWindow();
            w.Place(bounds, frame.Width, frame.Height, image);
            _instance = w;

            w.Activate();
            try { w.KeyCatcher.Focus(FocusState.Programmatic); } catch { }
            w.StartIntro();

            AppLog.Info("freeview", $"自由视角已打开：{frame.Width}x{frame.Height}px @{bounds.X},{bounds.Y}");
        }
        catch (Exception ex)
        {
            AppLog.Exception("freeview", ex, "打开自由视角");
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>主窗口所在的那块显示器（整块，含任务栏；教学机基本就一块）。</summary>
    private static RectInt32 ActiveDisplayBounds()
    {
        try
        {
            if (App.MainWindow is not null)
            {
                var hwnd = WindowNative.GetWindowHandle(App.MainWindow);
                var id = Win32Interop.GetWindowIdFromWindow(hwnd);
                var area = DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary);
                if (area is not null) return area.OuterBounds;
            }
        }
        catch { }

        return DisplayArea.Primary.OuterBounds;
    }

    private void Place(RectInt32 bounds, int frameW, int frameH, BitmapImage image)
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        _appWindow.Title = "自由视角";
        _appWindow.IsShownInSwitchers = false;

        if (_appWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = true;
        }

        // ⚠️ 不能只 KillSystemBorder：那只改颜色，Win11 仍会在窗口外面描 1px 的浅色边
        //    （实测屏幕四周一圈 #F0F0F0）。要真正的无边框得连厚度一起去掉。
        WindowChrome.RemoveBorder(hwnd, rounded: false, dark: true);
        ThemeHost.Apply(Root);

        _appWindow.MoveAndResize(bounds);

        // 先落到目标屏再量 DPI：多屏不同缩放时才算得准
        var scale = Scale();
        Stage.Width = frameW / scale;
        Stage.Height = frameH / scale;
        Shot.Source = image;

        ApplyTransform();
    }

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

    // ── 开场动画 ─────────────────────────────────────────────

    private void StartIntro()
    {
        _animating = true;
        _animStartMs = Environment.TickCount64;
        CompositionTarget.Rendering += OnIntroFrame;
    }

    private void StopIntro()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnIntroFrame;
    }

    private void OnIntroFrame(object? sender, object e)
    {
        var ms = Environment.TickCount64 - _animStartMs;

        // 内容缩小：1 → 0.88，缓出
        var k1 = Math.Clamp(ms / (double)ShrinkMs, 0, 1);
        var eased = 1 - Math.Pow(1 - k1, 3);
        _scale = 1 + (RestScale - 1) * eased;
        _tx = 0;
        _ty = 0;
        ApplyTransform();

        // 流光：高光沿四边跑一圈；四条边各自错开相位，看上去是一道光绕着屏幕转
        var p = Math.Clamp(ms / (double)GlowSweepMs, 0, 1);
        Sweep(_brushH, p, 0.00);
        Sweep(_brushH2, p, 0.50);
        Sweep(_brushV, p, 0.75);
        Sweep(_brushV2, p, 0.25);

        Glow.Opacity = ms < 90
            ? ms / 90.0
            : ms < GlowFadeStartMs
                ? 1
                : Math.Max(0, 1 - (ms - GlowFadeStartMs) / (double)GlowFadeMs);

        // 提示与关闭键：500ms 后淡入
        var fade = Math.Clamp((ms - FadeInStartMs) / (double)FadeInMs, 0, 1);
        HintBar.Opacity = fade;
        CloseButton.Opacity = fade * 0.75;

        if (ms < IntroMs) return;

        StopIntro();
        Glow.Visibility = Visibility.Collapsed;
        _interactive = true;

        HintHide();
    }

    /// <summary>让一条边刷子的高光中心挪到 <paramref name="phase"/> 处（0..1，含越界环绕）。</summary>
    private static void Sweep(LinearGradientBrush brush, double p, double offset)
    {
        var t = p + offset;
        t -= Math.Floor(t);

        var center = -0.25 + 1.5 * t;
        var horizontal = Math.Abs(brush.EndPoint.Y - brush.StartPoint.Y) < 0.0001;

        brush.StartPoint = horizontal ? new Point(center - 0.5, 0) : new Point(0, center - 0.5);
        brush.EndPoint = horizontal ? new Point(center + 0.5, 0) : new Point(0, center + 0.5);
    }

    private void HintHide()
    {
        try
        {
            _hintTimer ??= DispatcherQueue.CreateTimer();
            _hintTimer.Interval = TimeSpan.FromMilliseconds(HintHideMs);
            _hintTimer.IsRepeating = false;
            _hintTimer.Tick += (_, _) =>
            {
                _hintTimer!.Stop();
                HintBar.Visibility = Visibility.Collapsed;
            };
            _hintTimer.Start();
        }
        catch { }
    }

    private static LinearGradientBrush MakeEdgeBrush(bool horizontal)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1),
        };

        brush.GradientStops.Add(new GradientStop
        {
            Offset = 0,
            Color = Color.FromArgb(0, 0x4C, 0xC2, 0xFF),
        });
        brush.GradientStops.Add(new GradientStop
        {
            Offset = 0.5,
            Color = Color.FromArgb(255, 0xB8, 0xE4, 0xFF),
        });
        brush.GradientStops.Add(new GradientStop
        {
            Offset = 1,
            Color = Color.FromArgb(0, 0x4C, 0xC2, 0xFF),
        });
        return brush;
    }

    // ── 变换 ─────────────────────────────────────────────────

    private void ApplyTransform()
    {
        StageTransform.ScaleX = _scale;
        StageTransform.ScaleY = _scale;
        StageTransform.TranslateX = _tx;
        StageTransform.TranslateY = _ty;
    }

    /// <summary>以视口内的 <paramref name="p"/> 为锚点缩放：指针下的内容点保持不动。</summary>
    private void ZoomAt(Point p, double factor)
    {
        var target = Math.Clamp(_scale * factor, MinScale, MaxScale);
        if (Math.Abs(target - _scale) < 1e-6) return;

        var cx = Viewport.ActualWidth / 2;
        var cy = Viewport.ActualHeight / 2;

        _tx = p.X - cx - (target / _scale) * (p.X - cx - _tx);
        _ty = p.Y - cy - (target / _scale) * (p.Y - cy - _ty);
        _scale = target;

        ApplyTransform();
    }

    private void ResetView()
    {
        _scale = RestScale;
        _tx = 0;
        _ty = 0;
        ApplyTransform();
    }

    // ── 输入 ─────────────────────────────────────────────────

    private void Viewport_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!_interactive) return;

        var pt = e.GetCurrentPoint(Viewport);
        var factor = Math.Pow(1.15, pt.Properties.MouseWheelDelta / 120.0);
        ZoomAt(pt.Position, factor);
        e.Handled = true;
    }

    private void Viewport_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_interactive) return;

        var cp = e.GetCurrentPoint(Viewport);

        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            _touches[e.Pointer.PointerId] = cp.Position;
            if (_touches.Count == 2) BeginPinch();
            try { Viewport.CapturePointer(e.Pointer); } catch { }
            e.Handled = true;
            return;
        }

        if (_dragPointer is not null) return;

        // 双击复位
        var now = Environment.TickCount64;
        var dx = cp.Position.X - _lastClickPos.X;
        var dy = cp.Position.Y - _lastClickPos.Y;
        if (now - _lastClickMs <= 380 && dx * dx + dy * dy <= 100)
        {
            _lastClickMs = 0;
            ResetView();
        }
        else
        {
            _lastClickMs = now;
            _lastClickPos = cp.Position;
        }

        _dragPointer = e.Pointer.PointerId;
        _lastPoint = cp.Position;
        try { Viewport.CapturePointer(e.Pointer); } catch { }
        e.Handled = true;
    }

    private void Viewport_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_interactive) return;

        var pos = e.GetCurrentPoint(Viewport).Position;

        if (_touches.ContainsKey(e.Pointer.PointerId))
        {
            _touches[e.Pointer.PointerId] = pos;
            if (_touches.Count == 2) ApplyPinch();
            return;
        }

        if (_dragPointer != e.Pointer.PointerId) return;

        _tx += pos.X - _lastPoint.X;
        _ty += pos.Y - _lastPoint.Y;
        _lastPoint = pos;

        ApplyTransform();
    }

    private void Viewport_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        EndPointer(e);
    }

    private void Viewport_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        EndPointer(e);
    }

    private void EndPointer(PointerRoutedEventArgs e)
    {
        var id = e.Pointer.PointerId;

        if (_touches.Remove(id))
        {
            // 双指松开一根后，剩下一根接着当拖动（从它当前的位置起算）
            if (_touches.Count == 1)
            {
                foreach (var kv in _touches)
                {
                    _dragPointer = kv.Key;
                    _lastPoint = kv.Value;
                }
            }
            else if (_touches.Count == 0)
            {
                _dragPointer = null;
            }
            return;
        }

        if (_dragPointer == id)
        {
            _dragPointer = null;
            try { Viewport.ReleasePointerCapture(e.Pointer); } catch { }
        }
    }

    private void BeginPinch()
    {
        var pts = TwoTouches();
        if (pts is null) return;

        _pinchMid0 = Mid(pts[0], pts[1]);
        _pinchDist0 = Math.Max(1, Dist(pts[0], pts[1]));
        _pinchScale0 = _scale;
        _pinchTx0 = _tx;
        _pinchTy0 = _ty;
    }

    private void ApplyPinch()
    {
        var pts = TwoTouches();
        if (pts is null) return;

        var mid = Mid(pts[0], pts[1]);
        var dist = Math.Max(1, Dist(pts[0], pts[1]));
        var target = Math.Clamp(_pinchScale0 * (dist / _pinchDist0), MinScale, MaxScale);

        // 保持起始中点下的内容点跟着当前中点走（两指同时拖动屏幕也一起平移）
        var cx = Viewport.ActualWidth / 2;
        var cy = Viewport.ActualHeight / 2;
        var ux = cx + (_pinchMid0.X - cx - _pinchTx0) / _pinchScale0;
        var uy = cy + (_pinchMid0.Y - cy - _pinchTy0) / _pinchScale0;

        _scale = target;
        _tx = mid.X - cx - target * (ux - cx);
        _ty = mid.Y - cy - target * (uy - cy);

        ApplyTransform();
    }

    private List<Point>? TwoTouches()
    {
        if (_touches.Count < 2) return null;

        var list = new List<Point>(2);
        foreach (var kv in _touches)
        {
            list.Add(kv.Value);
            if (list.Count == 2) break;
        }
        return list;
    }

    private static Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static double Dist(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // ── 退出 ─────────────────────────────────────────────────

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
