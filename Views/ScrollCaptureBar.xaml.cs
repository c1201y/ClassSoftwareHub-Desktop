using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 长截屏的控制条（2026-12-06）。
///
/// <para>
/// 用户框好区域后它浮在选区外面，负责三件事：显示截到的样子、提醒"接着滚"、随时能停。
/// 抓帧由 <see cref="ScrollCaptureSession"/> 在后台跑，这里只显示和收尾。
/// </para>
/// </summary>
public sealed partial class ScrollCaptureBar : Window
{
    private const int GwlExStyle = -20;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExToolWindow = 0x00000080;

    private static ScrollCaptureBar? _instance;

    private readonly ScrollCaptureSession _session;
    private readonly int _rx, _ry, _rw, _rh;      // 选区（物理像素）
    private readonly IntPtr _hwnd;
    private bool _mustHide;                        // 控制条和选区重叠 → 抓帧时要藏起来
    private bool _closing;

    private ScrollCaptureBar(int x, int y, int w, int h)
    {
        InitializeComponent();

        _rx = x;
        _ry = y;
        _rw = w;
        _rh = h;
        _session = new ScrollCaptureSession(x, y, w, h);

        var hwnd = WindowNative.GetWindowHandle(this);
        _hwnd = hwnd;
        var app = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        app.Title = "长截屏";
        app.IsShownInSwitchers = false;

        if (app.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = true;
        }

        // 不抢焦点：用户在滚页面，控制条要是抢了焦点，滚轮就滚到我们自己身上了
        try
        {
            var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex | WsExNoActivate | WsExToolWindow));
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:68", __ex); }

        // 去掉系统描的那 1px 浅色边（跟贴图、框选层同一个坑）
        WindowChrome.RemoveBorder(hwnd, rounded: false, dark: true);

        Place();

        _session.Progress += OnProgress;
        _session.BeforeGrab += OnBeforeGrab;
        _session.AfterGrab += OnAfterGrab;

        Closed += (_, _) =>
        {
            if (ReferenceEquals(_instance, this)) _instance = null;
            _session.Progress -= OnProgress;
            _session.BeforeGrab -= OnBeforeGrab;
            _session.AfterGrab -= OnAfterGrab;
            _session.Dispose();
        };
    }

    /// <summary>框选层确认区域后调它。坐标是物理像素。</summary>
    public static void Show(int x, int y, int w, int h)
    {
        try
        {
            if (_instance is not null) return;

            var bar = new ScrollCaptureBar(x, y, w, h);
            _instance = bar;
            bar.Activate();
            bar._session.Start();

            ScreenCapture.Log($"长截屏会话开始：{w}×{h} @{x},{y}（控制条{(bar._mustHide ? "压住选区，抓帧时隐藏" : "在选区外")}）");
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏控制条打开失败: " + ex);
        }
    }

    // ── 摆放 ───────────────────────────────────────────────────

    private void Place()
    {
        var scale = DpiScale();

        Root.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var dw = Root.DesiredSize.Width > 0 ? Root.DesiredSize.Width : 460;
        var dh = Root.DesiredSize.Height > 0 ? Root.DesiredSize.Height : 108;

        var bw = (int)Math.Round(dw * scale);
        var bh = (int)Math.Round(dh * scale);
        var gap = (int)Math.Round(12 * scale);

        var area = DisplayArea.GetFromRect(new RectInt32(_rx, _ry, _rw, _rh), DisplayAreaFallback.Nearest).WorkArea;
        var left = area.X;
        var top = area.Y;
        var right = area.X + area.Width;
        var bottom = area.Y + area.Height;

        var bx = _rx;
        var by = _ry + _rh + gap;                      // 优先贴在选区下方

        if (by + bh > bottom)
        {
            by = _ry - bh - gap;                       // 下面放不下就放上面
            if (by < top)
            {
                by = Math.Clamp(_ry + _rh - bh, top, Math.Max(top, bottom - bh));

                var sideX = _rx + _rw + gap;           // 上下都不行就放右边
                if (sideX + bw <= right) bx = sideX;
                else
                {
                    sideX = _rx - bw - gap;            // 再不行放左边
                    bx = sideX >= left ? sideX : Math.Max(left, right - bw);
                }
            }
        }

        bx = Math.Clamp(bx, left, Math.Max(left, right - bw));
        by = Math.Clamp(by, top, Math.Max(top, bottom - bh));

        // 和选区有没有重叠？重叠的话抓帧那几毫秒得把自己藏起来，否则会被截进图里
        _mustHide = bx < _rx + _rw && bx + bw > _rx && by < _ry + _rh && by + bh > _ry;

        // 探测条贴在离控制条最远的那一边：控制条压住上半块时改看下边
        _session.ProbeAtBottom = _mustHide && by < _ry + _rh / 2;

        AppWindow.MoveAndResize(new RectInt32(bx, by, bw, bh));
    }

    // ── 会话反馈 ───────────────────────────────────────────────

    private void OnProgress()
    {
        DispatcherQueue.TryEnqueue(UpdatePreview);
    }

    private void UpdatePreview()
    {
        if (_closing) return;

        try
        {
            Counter.Text = _session.Status;

            var thumb = _session.Thumbnail(120 * 2, 84 * 2);
            if (thumb is null) return;

            var (bgra, w, h) = thumb.Value;
            var frame = new ScreenFrame { Bgra = bgra, Width = w, Height = h };
            var bmp = ScreenCapture.ToBmp(frame);
            if (bmp is null) return;

            ThumbEmpty.Visibility = Visibility.Collapsed;
            _ = SetThumbAsync(bmp);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:187", __ex); }
    }

    private async Task SetThumbAsync(byte[] bmp)
    {
        try
        {
            var img = await ScreenCapture.ToImageAsync(bmp);
            if (img is not null && !_closing) Thumb.Source = img;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:197", __ex); }
    }

    /// <summary>
    /// 抓帧前把自己藏起来（只在压住选区时）。
    ///
    /// ⚠️ 这里**直接在调用线程上调**，不能排队到 UI 线程：抓帧就在几毫秒后，
    ///    排队到 UI 线程根本来不及，控制条会被截进长图里。
    ///    藏完等 45ms 让桌面合成刷新一帧，BitBlt 读到的才是没有我们的画面。
    /// </summary>
    private void OnBeforeGrab()
    {
        if (!_mustHide) return;

        try
        {
            ShowWindow(_hwnd, SwHide);
            System.Threading.Thread.Sleep(45);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:216", __ex); }
    }

    private void OnAfterGrab()
    {
        if (!_mustHide) return;

        try { ShowWindow(_hwnd, SwShowNoActivate); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:223", __ex); }
    }

    // ── 收尾 ───────────────────────────────────────────────────

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        _closing = true;

        try
        {
            var shot = _session.Finish();
            var frame = shot.Frame;

            Close();

            if (frame is null)
            {
                ScreenCapture.Log("长截屏没有结果：" + shot.Note);
                return;
            }

            ScreenCapture.Log($"长截屏完成：{frame.Width}×{frame.Height}（{shot.Note}）");
            SnipEditorWindow.Open(frame, 0, 0, frame.Width, frame.Height, shot.Note);
            TeachingActions.RefocusPrevious();
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏收尾失败: " + ex);
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        _closing = true;

        try
        {
            _session.Cancel();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:266", __ex); }

        ScreenCapture.Log("长截屏取消");
        Close();
    }

    private double DpiScale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            if (dpi > 0) return dpi / 96.0;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCaptureBar", "Views/ScrollCaptureBar.xaml.cs:279", __ex); }
        return 1.0;
    }

    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
