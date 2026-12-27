using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services.Usb;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// U 盘提示的「流光」层（2026-12-26 加）：
///
/// <para>
/// 一个点击穿透的 Win32 分层窗口（WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE），
/// 用 <c>UpdateLayeredWindow</c> 提交预乘 ARGB 位图，窗口本身不抢焦点、不挡鼠标。
/// 位置由设置里选的 USB 接口点决定，光从该点向屏幕内侧呈扇形发散：
/// 短促推出（射线由短变长）→ 流光沿射线向外流动 + 轻微呼吸 → 淡出，约 3.5 秒后销毁。
/// </para>
/// <para>
/// 硬件加速的 WinUI 窗口做不了真正的逐像素透明，这里用 GDI 位图直接合成（每帧只做查表 + 整数混合），
/// 窗口最大 500×338 物理像素，6080 帧级开销很小；所有 Win32 句柄都在 UI 线程创建 / 销毁。
/// </para>
/// </summary>
public static class UsbPortGlowOverlay
{
    private const int CrossDip = 540;
    private const int DepthDip = 336;
    private const double MaxRadiusDip = 290;
    private const double IntroSec = 0.36;
    private const double BeamFadeStart = 2.55;
    private const double BeamFadeLen = 0.95;
    private const double HaloFadeStart = 2.95;
    private const double HaloFadeLen = 0.80;
    private const double TotalSec = 3.80;

    private const uint WsPopup = 0x80000000;
    private const int WsExTopmost = 0x00000008;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const uint UlwAlpha = 0x00000002;
    private const uint DibRgbColors = 0;

    private static readonly IntPtr HwndTopmost = new(-1);

    // 射线参数：角度（度）、角宽（度）、相对长度系数；固定表保证每次形状一致
    private static readonly double[] BeamDeg =
    {
        -55, -48, -41, -34, -27, -20, -13, -6, 2, 10, 18, 27, 36, 45, 54,
    };

    private static readonly double[] BeamWidthDeg =
    {
        2.4, 3.0, 2.2, 3.4, 2.6, 3.0, 2.8, 3.2, 2.5, 3.1, 2.5, 3.3, 2.2, 3.0, 2.6,
    };

    private static readonly double[] BeamLenFactor =
    {
        0.62, 0.78, 0.70, 0.90, 0.82, 0.97, 0.88, 1.00, 1.00, 0.94, 0.90, 0.84, 0.76, 0.80, 0.64,
    };

    private static readonly string WindowClassName = "CshUsbPortGlowOverlay";

    private static ushort _classAtom;
    private static WndProcDelegate? _wndProc;

    private static IntPtr _hwnd;
    private static IntPtr _screenDc;
    private static IntPtr _memDc;
    private static IntPtr _dib;
    private static IntPtr _oldBmp;
    private static IntPtr _bits;
    private static int _w;
    private static int _h;
    private static int _winX;
    private static int _winY;
    private static bool _active;
    private static long _startTicks;
    private static bool _ulwFailed;

    private static byte[]? _beamMap;
    private static byte[]? _haloMap;
    private static byte[]? _radialMap;
    private static byte[]? _phaseMap;
    private static int[]? _pixels;

    private static readonly byte[] SinLut = BuildSinLut();

    private static byte[] BuildSinLut()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var pulse = 0.68 + 0.32 * Math.Sin(i * 2 * Math.PI / 256.0);
            table[i] = (byte)Math.Clamp((int)Math.Round(pulse * 255), 0, 255);
        }
        return table;
    }

    public static void Show(string edge, double ratio)
    {
        try
        {
            Dismiss();
            EnsureWindowClass();

            var bounds = DisplayArea.Primary.OuterBounds;
            var location = new UsbPortLocation(edge, ratio);
            var (px, py) = UsbPortPositions.ToScreenPixel(location, bounds);

            var scale = Math.Clamp(GetDpiForSystem() / 96.0, 0.75, 4.0);
            var vertical = edge is "left" or "right";
            var wDip = vertical ? DepthDip : CrossDip;
            var hDip = vertical ? CrossDip : DepthDip;
            _w = Math.Max(180, (int)Math.Round(wDip * scale));
            _h = Math.Max(180, (int)Math.Round(hDip * scale));

            switch (edge)
            {
                case "top":
                    _winX = px - _w / 2;
                    _winY = py;
                    break;
                case "left":
                    _winX = px;
                    _winY = py - _h / 2;
                    break;
                case "right":
                    _winX = px - _w + 1;
                    _winY = py - _h / 2;
                    break;
                default:
                    _winX = px - _w / 2;
                    _winY = py - _h + 1;
                    break;
            }

            var portX = px - _winX;
            var portY = py - _winY;
            var masks = UsbArrivalFlyoutWindow.GetExpandedScreenRects();

            if (!CreateLayeredWindow(out var error))
            {
                AppLog.Warn("usb", $"创建流光窗口失败：{error}");
                Dismiss();
                return;
            }

            BuildTextures(edge, portX, portY, scale, masks);

            var screens = GetDC(IntPtr.Zero);
            _screenDc = screens;
            _memDc = CreateCompatibleDC(screens);
            if (_memDc == IntPtr.Zero) { Dismiss(); return; }

            var bmi = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = _w,
                biHeight = -_h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            };
            _dib = CreateDIBSection(_memDc, ref bmi, DibRgbColors, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || _bits == IntPtr.Zero) { Dismiss(); return; }
            _oldBmp = SelectObject(_memDc, _dib);

            _ulwFailed = false;
            _startTicks = Stopwatch.GetTimestamp();
            _active = true;
            CompositionTarget.Rendering += OnRendering;

            RenderFrame(0);
            ShowWindow(_hwnd, SwShowNoActivate);
            // 流光层在防撞提醒之上：提醒窗也是置顶窗，这里把流光抬到最上层
            BringToTop();
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "显示 U 盘端口流光");
            Dismiss();
        }
    }

    public static void Dismiss()
    {
        _active = false;

        if (_hwnd != IntPtr.Zero || _classAtom != 0)
        {
            try { CompositionTarget.Rendering -= OnRendering; } catch { }
        }

        if (_hwnd != IntPtr.Zero)
        {
            try { ShowWindow(_hwnd, SwHide); } catch { }
            try { DestroyWindow(_hwnd); } catch { }
            _hwnd = IntPtr.Zero;
        }

        if (_memDc != IntPtr.Zero && _oldBmp != IntPtr.Zero)
        {
            try { SelectObject(_memDc, _oldBmp); } catch { }
            _oldBmp = IntPtr.Zero;
        }
        if (_dib != IntPtr.Zero)
        {
            try { DeleteObject(_dib); } catch { }
            _dib = IntPtr.Zero;
            _bits = IntPtr.Zero;
        }
        if (_memDc != IntPtr.Zero)
        {
            try { DeleteDC(_memDc); } catch { }
            _memDc = IntPtr.Zero;
        }
        if (_screenDc != IntPtr.Zero)
        {
            try { ReleaseDC(IntPtr.Zero, _screenDc); } catch { }
            _screenDc = IntPtr.Zero;
        }

        _beamMap = null;
        _haloMap = null;
        _radialMap = null;
        _phaseMap = null;
        _pixels = null;
    }

    private static bool CreateLayeredWindow(out string error)
    {
        error = "";
        var exStyle = WsExTopmost | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;
        _hwnd = CreateWindowExW(exStyle, WindowClassName, "UsbPortGlow", WsPopup,
            _winX, _winY, _w, _h, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            error = $"hr=0x{Marshal.GetLastWin32Error():X8}";
            return false;
        }
        return true;
    }

    /// <summary>把流光窗口提到所有置顶窗之上（含防撞提醒），避免被提醒卡片挡住。</summary>
    private static void BringToTop()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            _ = SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbPortGlowOverlay", "Views/UsbPortGlowOverlay.cs:BringToTop", ex);
        }
    }

    private static void EnsureWindowClass()
    {
        if (_classAtom != 0) return;

        _wndProc = DefWindowProcW;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandleW(null),
            lpszClassName = WindowClassName,
        };
        _classAtom = RegisterClassExW(ref wc);
    }

    /// <summary>按接口点和停靠边预计算每个像素的射线强度 / 光晕 / 流向相位（只算一次）。</summary>
    private static void BuildTextures(string edge, int portX, int portY, double scale, IReadOnlyList<RectInt32> masks)
    {
        var count = _w * _h;
        var beams = new byte[count];
        var halo = new byte[count];
        var radial = new byte[count];
        var phase = new byte[count];

        double nx, ny, tx, ty;
        switch (edge)
        {
            case "top": nx = 0; ny = 1; tx = 1; ty = 0; break;
            case "left": nx = 1; ny = 0; tx = 0; ty = 1; break;
            case "right": nx = -1; ny = 0; tx = 0; ty = 1; break;
            default: nx = 0; ny = -1; tx = 1; ty = 0; break;
        }

        var beamRad = new double[BeamDeg.Length];
        var beamWidthRad = new double[BeamDeg.Length];
        var beamLenDip = new double[BeamDeg.Length];
        for (var k = 0; k < BeamDeg.Length; k++)
        {
            beamRad[k] = BeamDeg[k] * Math.PI / 180.0;
            beamWidthRad[k] = BeamWidthDeg[k] * Math.PI / 180.0;
            beamLenDip[k] = MaxRadiusDip * BeamLenFactor[k];
        }

        for (var y = 0; y < _h; y++)
        {
            var dy = y - portY;
            for (var x = 0; x < _w; x++)
            {
                var dx = x - portX;

                var alongPx = dx * nx + dy * ny;
                if (alongPx < -2 * scale) continue;

                var latPx = dx * tx + dy * ty;
                var u = Math.Max(0, alongPx) / scale;
                var v = latPx / scale;
                var rDip = Math.Sqrt(u * u + v * v);
                if (rDip > MaxRadiusDip + 12) continue;

                // 已经展开的 U 盘卡片压在流光上面：卡片矩形内的像素留空，别让光糊到字和按钮上
                if (masks.Count > 0)
                {
                    var sx = _winX + x;
                    var sy = _winY + y;
                    var masked = false;
                    foreach (var m in masks)
                    {
                        if (sx >= m.X && sx < m.X + m.Width && sy >= m.Y && sy < m.Y + m.Height)
                        {
                            masked = true;
                            break;
                        }
                    }
                    if (masked) continue;
                }

                var idx = y * _w + x;
                var ang = Math.Atan2(v, u);

                double beamSum = 0;
                for (var k = 0; k < beamRad.Length; k++)
                {
                    var diff = ang - beamRad[k];
                    var w = beamWidthRad[k];
                    if (Math.Abs(diff) > w * 2.8) continue;

                    var xr = rDip / beamLenDip[k];
                    if (xr >= 1) continue;

                    var g = Math.Exp(-(diff * diff) / (w * w));
                    var tail = xr < 0.62 ? 1.0 : 1.0 - SmoothStep(0.62, 1.0, xr);
                    var start = Math.Min(1.0, rDip / 7.0);
                    beamSum += g * tail * start * (0.82 + 0.32 * BeamLenFactor[k]);
                }

                var fan = Math.Exp(-(ang * ang) / 1.15) * Math.Max(0, 1.0 - rDip / 262.0) * 0.24 * Math.Min(1.0, rDip / 8.0);
                beams[idx] = (byte)Math.Clamp((int)Math.Round((beamSum + fan) * 255.0), 0, 255);

                var core = Math.Min(1.0,
                    Math.Exp(-rDip / 26.0) * 1.00 +
                    Math.Exp(-rDip / 82.0) * 0.46 +
                    Math.Exp(-rDip / 178.0) * 0.16);
                // 光晕在窗口半径内收干净，避免窗口边界切出一圈硬边
                core *= 1.0 - SmoothStep(226.0, 288.0, rDip);
                halo[idx] = (byte)Math.Clamp((int)Math.Round(core * 255.0), 0, 255);

                radial[idx] = (byte)Math.Clamp((int)Math.Round(rDip / MaxRadiusDip * 255.0), 0, 255);
                phase[idx] = (byte)((int)Math.Floor(rDip * 3.6 + ang * 14.0) & 255);
            }
        }

        _beamMap = beams;
        _haloMap = halo;
        _radialMap = radial;
        _phaseMap = phase;
        _pixels = new int[count];
    }

    private static double SmoothStep(double from, double to, double value)
    {
        var t = Math.Clamp((value - from) / (to - from), 0.0, 1.0);
        return t * t * (3 - 2 * t);
    }

    private static void OnRendering(object? sender, object e)
    {
        if (!_active) return;

        var t = (Stopwatch.GetTimestamp() - _startTicks) / (double)Stopwatch.Frequency;
        if (t >= TotalSec)
        {
            Dismiss();
            return;
        }

        RenderFrame(t);
    }

    private static void RenderFrame(double t)
    {
        if (!_active || _pixels is null || _beamMap is null || _haloMap is null ||
            _radialMap is null || _phaseMap is null || _memDc == IntPtr.Zero || _bits == IntPtr.Zero)
            return;

        var intro = Math.Clamp(t / IntroSec, 0.0, 1.0);
        var introEase = 1.0 - Math.Pow(1.0 - intro, 3.0);
        var beat = 0.86 + 0.14 * Math.Sin(t * 5.0);
        var beamFade = t < BeamFadeStart ? 1.0 : Math.Clamp(1.0 - (t - BeamFadeStart) / BeamFadeLen, 0.0, 1.0);
        var haloFade = t < HaloFadeStart ? 1.0 : Math.Clamp(1.0 - (t - HaloFadeStart) / HaloFadeLen, 0.0, 1.0);

        var reveal = (int)Math.Clamp(Math.Round(introEase * 255.0 + 20.0), 0, 255);
        var beamPeak = (int)Math.Round(beamFade * 255.0);
        var haloPeak = (int)Math.Round(haloFade * beat * (0.30 + 0.70 * introEase) * 255.0);
        var flow = (int)(t * 560.0) & 255;

        var pixels = _pixels;
        var beams = _beamMap;
        var halos = _haloMap;
        var radial = _radialMap;
        var phase = _phaseMap;
        var sin = SinLut;

        if (beamPeak <= 0 && haloPeak <= 0)
        {
            Array.Clear(pixels, 0, pixels.Length);
            Flush();
            return;
        }

        for (var i = 0; i < pixels.Length; i++)
        {
            var b = beams[i];
            var beam = 0;

            if (b != 0)
            {
                var r = radial[i];
                if (r < reveal)
                {
                    var edge = reveal - r;
                    var bv = edge >= 34 ? b : (b * edge) / 34;
                    var pulse = sin[(phase[i] - flow) & 255];
                    beam = (((bv * pulse) >> 8) * beamPeak) >> 8;
                }
            }

            var hl = (int)halos[i];
            if (hl != 0 && haloPeak > 0) hl = (hl * haloPeak) >> 8; else hl = 0;

            var a = beam + hl;
            if (a <= 0)
            {
                pixels[i] = 0;
                continue;
            }

            if (a > 255)
            {
                beam = (beam * 255) / a;
                hl = (hl * 255) / a;
                a = 255;
            }

            var g = (beam * 206 + hl * 242) / 255;
            var bl = (beam * 114 + hl * 200) / 255;
            if (g > a) g = a;
            if (bl > a) bl = a;

            // 预乘 ARGB：R=255 → 预乘后 R 就等于 A
            pixels[i] = (a << 24) | (a << 16) | (g << 8) | bl;
        }

        Flush();
    }

    private static void Flush()
    {
        if (_pixels is null || _bits == IntPtr.Zero || _hwnd == IntPtr.Zero) return;

        try
        {
            Marshal.Copy(_pixels, 0, _bits, _pixels.Length);

            var ptDst = new PointStruct { X = _winX, Y = _winY };
            var size = new SizeStruct { CX = _w, CY = _h };
            var ptSrc = new PointStruct { X = 0, Y = 0 };
            var blend = new BlendFunction
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = 1,          // AC_SRC_ALPHA
            };

            if (!UpdateLayeredWindow(_hwnd, _screenDc, ref ptDst, ref size, _memDc, ref ptSrc, 0, ref blend, UlwAlpha))
            {
                if (!_ulwFailed)
                {
                    _ulwFailed = true;
                    AppLog.Warn("usb", $"刷新端口流光失败（hr=0x{Marshal.GetLastWin32Error():X8}）");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "刷新 U 盘端口流光");
            Dismiss();
        }
    }

    // ── Win32 ────────────────────────────────────────────────────────────

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeStruct
    {
        public int CX;
        public int CY;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PointStruct pptDst, ref SizeStruct psize,
        IntPtr hdcSrc, ref PointStruct pptSrc, int crKey, ref BlendFunction pblend, uint dwFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
