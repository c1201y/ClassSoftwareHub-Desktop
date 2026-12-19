using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 钉图（贴纸）：把一张图钉在屏幕上。
///
/// 规矩（都是踩出来的）：
///   · **1:1**：初始就是图片的原始像素大小，绝不拉伸铺满屏幕（大图就是大图，小图就是小图）；
///   · 窗口尺寸**就等于**图片尺寸（不再 +2 留边），配合深色底 → 没有白边；
///   · 拖四条边/四个角 = 等比缩放（对角/对边锚住不动），拖中间 = 挪位，滚轮也能缩；
///   · **触屏/笔另走一条路**：XAML Manipulation —— 单指拖 = 挪位、单指从边缘/角拖 = 改大小（判定放宽到 30dip）、
///     双指捏 = 缩放；**不能**用鼠标那套（`GetCursorPos` 在手指拖动时拿到的还是鼠标位置，等于拖不动）；
///   · 双击或右键（长按）关掉；`WS_EX_NOACTIVATE` 不抢焦点（上课时别把 PPT 顶掉）。
/// </summary>
public sealed partial class StickerWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int SwShowNoActivate = 4;
    private const double MinSide = 48;
    private const double MaxSide = 8000;
    private const double EdgeDip = 10;                 // 鼠标：离边多近算"要拖边框"
    private const double TouchEdgeDip = 30;            // 触屏/笔：手指比光标粗，判定放宽

    private static readonly List<StickerWindow> Keep = new();

    private readonly IntPtr _hwnd;
    private readonly IntPtr _oldExStyle;
    private int _pxW;
    private int _pxH;
    private int _origW;                                // 原始像素尺寸，Ctrl+0 复原用（2026-12-06）
    private int _origH;
    private double _scale = 1.0;

    private enum Mode
    {
        None,
        Move,
        Resize,
    }

    // zone：0=身体 1=左 2=右 3=上 4=下 5=左上 6=右上 7=左下 8=右下
    private Mode _mode = Mode.None;
    private int _zone;
    private POINT _startCursor;                        // 物理屏幕坐标（只给鼠标用）
    private RectInt32 _startRect;

    // —— 触屏/笔那条路（XAML Manipulation，全走"增量"，不读绝对坐标，不会自激）——
    private bool _manActive;
    private bool _manPinch;
    private int _manZone;
    private RectInt32 _manStartRect;
    private double _manDx;                             // 累计位移（DIP）
    private double _manDy;
    private double _manK = 1.0;                        // 累计缩放倍数
    private double _manPx;                             // 缩放锚点（窗口内 DIP）
    private double _manPy;

    private StickerWindow(int pxW, int pxH, int screenX, int screenY)
    {
        InitializeComponent();

        _pxW = Math.Max(1, pxW);
        _pxH = Math.Max(1, pxH);
        _origW = _pxW;
        _origH = _pxH;

        _hwnd = WindowNative.GetWindowHandle(this);
        var app = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd));
        app.Title = "贴图";
        app.IsShownInSwitchers = false;

        if (app.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = true;
        }

        _oldExStyle = GetWindowLongPtr(_hwnd, GwlExStyle);
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(_oldExStyle.ToInt64() | WsExNoActivate | WsExToolWindow));

        // 2026-12-06：原先只把边框颜色设成"无色"，窗口的 WS 框架还在，系统仍会画那一圈浅色边。
        // 改走完整去框架（WS_POPUP + WM_NCCALCSIZE 归零），贴图上就真的没有白边了。
        Core.WindowChrome.RemoveBorder(_hwnd, rounded: false, dark: true);

        Root.PointerPressed += Root_PointerPressed;
        Root.PointerMoved += Root_PointerMoved;
        Root.PointerReleased += Root_PointerReleased;
        Root.PointerCaptureLost += (_, _) => { _mode = Mode.None; };
        Root.PointerWheelChanged += Root_WheelChanged;
        Root.DoubleTapped += (_, _) => CloseSticker();
        Root.RightTapped += (_, _) => CloseSticker();

        // 描边只在"该出现的时候"出现（2026-12-06）：
        // 悬停/触摸时亮着，离开熄灭；刚贴上来再自动闪一次，告诉人这儿多了张图。
        Root.PointerEntered += (_, _) => ShowEdge(0.9);
        Root.PointerExited += (_, _) => HideEdge();
        Root.Tapped += (_, _) => FlashEdge();
        Root.Loaded += (_, _) => FlashEdge();

        // Ctrl+0 复原到原始像素、Ctrl+1 切回不透明（2026-12-06）。缩放全靠滚轮时，
        // 放大到很糊之后想回到 1:1 得一下下滑很多次，给个一键。
        try
        {
            // ⚠️ 不关掉这个，鼠标停在贴图上会浮出一个「Ctrl+0」的系统气泡（2026-12-06 实测，
            //    Nick 早先的截图里那个莫名其妙的黑框就是它）。贴图本身不该有这种提示。
            Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

            var acc0 = new KeyboardAccelerator { Key = VirtualKey.Number0, Modifiers = VirtualKeyModifiers.Control };
            acc0.Invoked += (_, a) => { ResetToOriginal(); a.Handled = true; };
            Root.KeyboardAccelerators.Add(acc0);

            var acc1 = new KeyboardAccelerator { Key = VirtualKey.Number1, Modifiers = VirtualKeyModifiers.Control };
            acc1.Invoked += (_, a) => { Root.Opacity = 1.0; a.Handled = true; };
            Root.KeyboardAccelerators.Add(acc1);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:134", __ex); }

        // 触屏/笔：交给 XAML 的 Manipulation（单指拖 = 挪位 / 边缘拖 = 改大小 / 双指捏 = 缩放）。
        // 鼠标那条路（绝对光标）保持原样，两条路按 PointerDeviceType 分工，不会打架。
        Root.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
        Root.ManipulationStarted += Root_ManipulationStarted;
        Root.ManipulationDelta += Root_ManipulationDelta;
        Root.ManipulationCompleted += Root_ManipulationCompleted;

        _scale = DpiScale();
        ApplyRect(screenX, screenY, _pxW, _pxH);

        Closed += (_, _) => Keep.Remove(this);
    }

    /// <summary>钉一张图。<paramref name="bmp"/> 可以是 PNG 或 BMP 字节（BitmapImage 会自己认）。</summary>
    public static void Pin(byte[] bmp, int screenX, int screenY, int pxW, int pxH)
    {
        try
        {
            var w = new StickerWindow(pxW, pxH, screenX, screenY);
            Keep.Add(w);
            _ = w.LoadAsync(bmp);

            w.Activate();                              // 先把窗口和内容层建起来（WinUI 没有 Show()）
            ShowWindow(w._hwnd, SwShowNoActivate);     // NOACTIVATE 的窗口只能这样显示出来
            UpdateWindow(w._hwnd);

            ScreenCapture.Log($"贴图已出: {pxW}x{pxH} @{screenX},{screenY}（当前共 {Keep.Count} 张）");
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("贴图失败: " + ex);
        }
    }

    private async Task LoadAsync(byte[] bmp)
    {
        try
        {
            var img = await ScreenCapture.ToImageAsync(bmp);
            if (img is not null) Shot.Source = img;
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("贴图载图失败: " + ex);
        }
    }

    private double DpiScale()
    {
        try
        {
            var dpi = GetDpiForWindow(_hwnd);
            if (dpi > 0) return dpi / 96.0;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:190", __ex); }
        return 1.0;
    }

    /// <summary>把窗口摆到 (x,y) 并设成 w×h **物理像素**（1:1 时 w/h 就是图片原始像素）。</summary>
    /// <summary>复原到原始像素尺寸，左上角不动（Ctrl+0，2026-12-06）。</summary>
    private void ResetToOriginal()
    {
        var x = AppWindow.Position.X;
        var y = AppWindow.Position.Y;

        // 尺寸变回原样时可能超出屏幕右/下边，往回收一点，别让窗口一半在屏幕外。
        var (vx, vy, vw, vh) = ScreenCapture.VirtualScreen();
        if (x + _origW > vx + vw) x = Math.Max(vx, vx + vw - _origW);
        if (y + _origH > vy + vh) y = Math.Max(vy, vy + vh - _origH);

        ApplyRect(x, y, _origW, _origH);
    }

    private void ApplyRect(int x, int y, int w, int h)
    {
        try
        {
            _pxW = Math.Clamp(w, (int)MinSide, (int)MaxSide);
            _pxH = Math.Clamp(h, (int)MinSide, (int)MaxSide);
            AppWindow.MoveAndResize(new RectInt32(x, y, _pxW, _pxH));
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("贴图摆位失败: " + ex.Message);
        }
    }

    // ── 指针 ─────────────────────────────────────────────────

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType.ToString() != "Mouse") return;   // 触屏/笔走 Manipulation 那条路
        var dip = e.GetCurrentPoint(Root).Position;
        _zone = ZoneOf(dip);
        _mode = _zone == 0 ? Mode.Move : Mode.Resize;
        _startCursor = CursorNow();
        _startRect = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, _pxW, _pxH);
        try { Root.CapturePointer(e.Pointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:233", __ex); }
        e.Handled = true;
    }

    private int ZoneOf(Point dip, double edge = EdgeDip)
    {
        var w = _pxW / _scale;
        var h = _pxH / _scale;
        var nearL = dip.X <= edge;
        var nearR = dip.X >= w - edge;
        var nearT = dip.Y <= edge;
        var nearB = dip.Y >= h - edge;

        if (nearL && nearT) return 5;
        if (nearR && nearT) return 6;
        if (nearL && nearB) return 7;
        if (nearR && nearB) return 8;
        if (nearL) return 1;
        if (nearR) return 2;
        if (nearT) return 3;
        if (nearB) return 4;
        return 0;
    }

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType.ToString() != "Mouse") return;   // 触屏/笔走 Manipulation 那条路
        if (_mode == Mode.None)
        {
            ShowHover(ZoneOf(e.GetCurrentPoint(Root).Position));
            return;
        }

        var cur = CursorNow();
        var dx = cur.X - _startCursor.X;
        var dy = cur.Y - _startCursor.Y;

        if (_mode == Mode.Move)
        {
            ApplyRect(_startRect.X + dx, _startRect.Y + dy, _startRect.Width, _startRect.Height);
            e.Handled = true;
            return;
        }

        ResizeBy(_zone, dx, dy);
        e.Handled = true;
    }

    /// <summary>等比缩放：角 = 沿主导轴，边 = 只按那条边的方向；锚住对面（边则锚对面边 + 另一轴居中）。</summary>
    private void ResizeBy(int zone, int dx, int dy)
    {
        double w0 = _startRect.Width;
        double h0 = _startRect.Height;
        var aspect = w0 / h0;

        double w;
        double h;
        if (zone is 1 or 2)
        {
            w = w0 + (zone == 2 ? dx : -dx);
            h = w / aspect;
        }
        else if (zone is 3 or 4)
        {
            h = h0 + (zone == 4 ? dy : -dy);
            w = h * aspect;
        }
        else
        {
            // 角：哪个方向动得多按哪个
            var dw = zone is 6 or 8 ? dx : -dx;
            var dh = zone is 7 or 8 ? dy : -dy;
            if (Math.Abs(dw) >= Math.Abs(dh)) { w = w0 + dw; h = w / aspect; }
            else { h = h0 + dh; w = h * aspect; }
        }

        w = Math.Clamp(w, MinSide, MaxSide);
        h = Math.Clamp(h, MinSide, MaxSide);

        // 定位：锚住"对面"
        double x = _startRect.X;
        double y = _startRect.Y;
        var right = _startRect.X + w0;
        var bottom = _startRect.Y + h0;

        if (zone is 1 or 5 or 7) x = right - w;                       // 左边动 → 右边锚住
        else if (zone is 2 or 6 or 8) x = _startRect.X;               // 右边动 → 左边锚住
        else x = _startRect.X + (w0 - w) / 2;                        // 上下边动 → 水平居中

        if (zone is 3 or 5 or 6) y = bottom - h;                     // 上边动 → 下边锚住
        else if (zone is 4 or 7 or 8) y = _startRect.Y;              // 下边动 → 上边锚住
        else y = _startRect.Y + (h0 - h) / 2;                        // 左右边动 → 垂直居中

        ApplyRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
    }

    // ── 触屏 / 笔（XAML Manipulation）──────────────────────────
    // 为什么不用鼠标那套：手指拖动时 `GetCursorPos` 拿到的是**鼠标**位置（手指走了鼠标没走）
    // → 位移恒为 0，贴图"拖不动"；而 Manipulation 给的是"相对上一次的增量"，跟绝对光标无关，
    // 也不会像"读回手指相对窗口的位置"那样自激震荡。

    private void Root_ManipulationStarted(object sender, ManipulationStartedRoutedEventArgs e)
    {
        if (e.PointerDeviceType.ToString() == "Mouse") return;   // 鼠标走指针那条路
        ResetManipulation(e.Position);
        if (_manZone != 0) ShowHover(_manZone);                       // 手指没有 hover，给个视觉反馈
        e.Handled = true;
    }

    private void Root_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        if (!_manActive || e.PointerDeviceType.ToString() == "Mouse") return;

        var pinch = Math.Abs(e.Delta.Scale - 1.0f) > 0.001f;
        if (pinch && !_manPinch)
        {
            // 手指刚变多：基准挪到"现在"，别把上一段单指拖的位移带进来
            _manPinch = true;
            _manZone = 0;
            _manDx = _manDy = 0;
            _manK = 1.0;
            _manStartRect = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, _pxW, _pxH);
            _manPx = e.Position.X;
            _manPy = e.Position.Y;
        }

        _manDx += e.Delta.Translation.X;
        _manDy += e.Delta.Translation.Y;

        if (_manZone != 0 && !_manPinch)
        {
            // 手指按在边缘/角上：跟鼠标一样等比改大小（增量喂给同一套 ResizeBy）
            ResizeBy(_manZone, (int)Math.Round(_manDx * _scale), (int)Math.Round(_manDy * _scale));
            e.Handled = true;
            return;
        }

        if (_manPinch) _manK = Math.Clamp(_manK * e.Delta.Scale, 0.15, 8.0);

        var w = Math.Clamp(_manStartRect.Width * _manK, MinSide, MaxSide);
        var h = Math.Clamp(_manStartRect.Height * _manK, MinSide, MaxSide);
        var k = w / _manStartRect.Width;                              // 夹过之后的真实倍数

        // 缩放锚点：捏合中心那个点在屏幕上尽量别跑
        var x = _manStartRect.X + _manDx * _scale + _manPx * _scale * (1 - k);
        var y = _manStartRect.Y + _manDy * _scale + _manPy * _scale * (1 - k);

        ApplyRect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
        e.Handled = true;
    }

    private void Root_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
    {
        _manActive = false;
        _manPinch = false;
        _manZone = 0;
        ScreenCapture.Log($"贴图：手指操作结束 → {_pxW}x{_pxH} @{AppWindow.Position.X},{AppWindow.Position.Y}");
    }

    private void ResetManipulation(Point at)
    {
        _manActive = true;
        _manPinch = false;
        _manZone = ZoneOf(at, TouchEdgeDip);
        _manStartRect = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, _pxW, _pxH);
        _manDx = _manDy = 0;
        _manK = 1.0;
        _manPx = at.X;
        _manPy = at.Y;
    }

    private void Root_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_mode == Mode.None) return;
        _mode = Mode.None;
        try { Root.ReleasePointerCapture(e.Pointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:408", __ex); }
        e.Handled = true;
    }

    private void Root_WheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(Root).Properties.MouseWheelDelta;
        if (delta == 0) return;

        // Alt + 滚轮 = 调不透明度（2026-12-06）：贴图常用来跟对面窗口对照，
        // 半透明才看得见底下那层。步长 10%，范围 20%~100%。
        if (IsDown(Windows.System.VirtualKey.Menu))
        {
            var next = Math.Clamp(Root.Opacity + (delta > 0 ? 0.1 : -0.1), 0.2, 1.0);
            Root.Opacity = next;
            e.Handled = true;
            return;
        }

        var factor = delta > 0 ? 1.1 : 1.0 / 1.1;

        // 以光标为锚点缩放（2026-12-06）：原来固定从左上角放大，光标指着的那块会跑掉，
        // 想放大看某个字得反复挪窗口。这里把左上角按比例往外推，让光标下的点在屏幕上不动。
        var cursor = e.GetCurrentPoint(Root).Position;         // 窗口内 DIP
        var anchorX = cursor.X * _scale;                        // 换算成窗口内物理像素
        var anchorY = cursor.Y * _scale;

        var w = _pxW * factor;
        var h = _pxH * factor;
        if (w < MinSide || h < MinSide || w > MaxSide || h > MaxSide) return;

        var newW = (int)Math.Round(w);
        var newH = (int)Math.Round(h);

        // 窗口位置按「锚点在窗口内的相对位置保持不变」反推。
        var ratioX = anchorX / _pxW;
        var ratioY = anchorY / _pxH;
        var newX = AppWindow.Position.X + (int)Math.Round(anchorX - newW * ratioX);
        var newY = AppWindow.Position.Y + (int)Math.Round(anchorY - newH * ratioY);

        ApplyRect(newX, newY, newW, newH);
        e.Handled = true;
    }

    /// <summary>当前是否按下某修饰键（2026-12-06）。</summary>
    private static bool IsDown(Windows.System.VirtualKey key)
    {
        try
        {
            return Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 悬停在边上时把**鼠标指针**换成对应方向的双箭头（2026-12-06）。
    ///
    /// <para>
    /// 原来是在那一条边上盖一块 6px 的蓝色带子。贴图本身没有边框之后那条带子太抢眼，
    /// 而且只在鼠标场景有用 —— 换成指针形状后，提示直接长在光标上，画面干净。
    /// </para>
    /// </summary>
    private void ShowHover(int zone)
    {
        try
        {
            if (zone == 0 || _mode != Mode.None)
            {
                Root.SetCursor(null);
                return;
            }

            Root.SetCursor(zone switch
            {
                1 or 2 => _cursorWE,
                3 or 4 => _cursorNS,
                5 or 8 => _cursorNWSE,
                6 or 7 => _cursorNESW,
                _ => null,
            });
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:494", __ex); }
    }

    private static readonly Microsoft.UI.Input.InputCursor? _cursorWE = MakeCursor(
        Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast);
    private static readonly Microsoft.UI.Input.InputCursor? _cursorNS = MakeCursor(
        Microsoft.UI.Input.InputSystemCursorShape.SizeNorthSouth);
    private static readonly Microsoft.UI.Input.InputCursor? _cursorNWSE = MakeCursor(
        Microsoft.UI.Input.InputSystemCursorShape.SizeNorthwestSoutheast);
    private static readonly Microsoft.UI.Input.InputCursor? _cursorNESW = MakeCursor(
        Microsoft.UI.Input.InputSystemCursorShape.SizeNortheastSouthwest);

    private static Microsoft.UI.Input.InputCursor? MakeCursor(Microsoft.UI.Input.InputSystemCursorShape shape)
    {
        try { return Microsoft.UI.Input.InputSystemCursor.Create(shape); }
        catch { return null; }
    }

    private void CloseSticker()
    {
        ScreenCapture.Log("贴图关闭");
        try { Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:515", __ex); }
    }

    private static POINT CursorNow() => GetCursorPos(out var p) ? p : default;

    /// <summary>去掉系统给无边框窗画的那 1px 边框（DWMWA_BORDER_COLOR = 34 / DWMWA_COLOR_NONE = 0xFFFFFFFE）。
    /// 不去的话，浅色底上那一圈就是肉眼看到的"黑边"。</summary>
    /// <summary>
    /// 显示 / 熄灭贴图描边（2026-12-06）。描边不是常驻的：常驻白边太碍眼，
    /// 全去掉又找不到贴图，所以只在"刚贴上来"和"鼠标/手指在图上"时出现。
    /// </summary>
    private void ShowEdge(double opacity)
    {
        try
        {
            FlashStory.Stop();
            EdgeLine.Opacity = opacity;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:533", __ex); }
    }

    private void HideEdge()
    {
        try
        {
            FlashStory.Stop();
            EdgeLine.Opacity = 0;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:543", __ex); }
    }

    /// <summary>亮一下再淡出：告诉用户"这里有一张贴图"，之后不再打扰。</summary>
    private void FlashEdge()
    {
        try
        {
            FlashStory.Stop();
            FlashStory.Begin();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:554", __ex); }
    }

    internal static void KillSystemBorder(IntPtr hwnd)
    {
        try
        {
            var none = unchecked((IntPtr)(long)0xFFFFFFFE);
            DwmSetWindowAttribute(hwnd, 34, ref none, IntPtr.Size);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("StickerWindow", "Views/StickerWindow.xaml.cs:564", __ex); }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref IntPtr value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}
