using System.Reflection;
using System.Runtime.InteropServices;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 独立启动画面窗口（2026-12-26 二改）：
/// <para>
/// 与主窗口是**两个东西**——进程最早期由 <see cref="Program.Main"/> 在独立 STA 线程创建，
/// 纯 Win32 分层窗口显示透明底 launch.png，屏幕居中、不抢焦点、不依赖 WinUI 初始化，
/// 因此几乎秒出现。主窗口在背后静默完成 Shell / 首页 / 横幅预加载，
/// 首屏就绪后由 <see cref="Dismiss"/> 淡出并销毁本窗口，再显示已加载好的主窗口。
/// </para>
/// <para>
/// ⛔ 显示白名单只认用户预期会看到窗口的冷启动：手动启动、开机自启 --minimized、
/// 重启应用、手动更新重启。自动更新后的托盘重启、审计、--palette、右键带文件、
/// 首次配置 OOBE、托盘唤回、单实例唤回一律不显示。
/// </para>
/// </summary>
public static class LaunchSplash
{
    private static volatile bool _started;
    private static volatile bool _dismissRequested;
    private static volatile bool _dismissed;
    private static volatile IntPtr _hwnd;

    private static readonly ManualResetEventSlim Ready = new(false);

    /// <summary>本趟是否启用了独立启动画面（供 App / MainWindow 决定是否延后显示主窗口）。</summary>
    public static bool IsShowing => _started && !_dismissed;

    /// <summary>在 WinUI 初始化之前调用；只在白名单命中的冷启动拉起启动画面。</summary>
    public static void TryStart(string[] args)
    {
        Diag("TryStart args=" + string.Join(" ", args));
        if (_started || !ShouldShow(args))
        {
            Diag("跳过启动画面");
            return;
        }
        Diag("白名单命中，准备拉起独立窗口");

        try
        {
            var asm = Assembly.GetExecutingAssembly();
            // 设置里关掉启动画面时，只换一张 1×1 透明空白图 —— 流程不变，屏幕上什么都看不到。
            // ⚠️ 此时 App.Settings 还没 Load（那在 App.OnLaunched 里），所以直接读存档里的字段。
            var enabled = ReadSplashEnabled();
            var suffix = enabled ? ".launch.png" : ".launch-blank.png";
            Diag("启动画面开关=" + enabled);
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            Diag("资源=" + (name ?? "(null)"));
            if (name is null) return;
            using var stream = asm.GetManifestResourceStream(name);
            if (stream is null) return;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var png = ms.ToArray();

            _started = true;
            var thread = new Thread(() => SplashThread(png))
            {
                IsBackground = true,
                Name = "csh-launch-splash"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            // 等窗口真正建好再让 WinUI 启动，保证 App 看到的是确定的状态（最多 600ms）
            Ready.Wait(600);
        }
        catch
        {
            // 启动画面纯装饰，任何异常都不能影响主程序启动
            _dismissed = true;
        }
    }

    /// <summary>结束启动画面：淡出并销毁独立窗口；可重复调用、可从任意线程调用。</summary>
    public static void Dismiss()
    {
        if (!_started || _dismissRequested) return;
        Diag("Dismiss");
        _dismissRequested = true;
        _dismissed = true;
        var hwnd = _hwnd;
        var posted = hwnd != IntPtr.Zero && PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        Diag($"Dismiss hwnd={hwnd.ToInt64()} posted={posted}");
    }

    private static bool ShouldShow(string[] args)
    {
        // 提权辅助进程无界面；自动更新后的托盘重启标记由 UpdateFlow 写入，命中即静默
        if (args.Any(a => a.Equals("--proxy-helper", StringComparison.OrdinalIgnoreCase))) return false;
        if (File.Exists(Path.Combine(Services.Updating.UpdateService.UpdatesDir, "relaunch-to-tray.flag")))
            return false;

        // 审计、命令面板 / 独立窗口、右键菜单带文件、调试诊断参数
        if (Core.NetAudit.TryParse(args, out _)) return false;
        foreach (var a in args)
        {
            if (a.Equals("--palette", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("--window=", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--md", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--color", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--qr", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--hash", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--ghost", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--oobe-preview", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--crash-test", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--snip-test", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--snip-test-scroll", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // 首次配置 OOBE 显示的是引导页，不播启动画面
        if (!File.Exists(App.Settings.FilePath)
            || App.Settings.Current.OobeState == OobeStates.Pending)
            return false;

        // 已有实例在跑：这一趟只是唤回旧窗口，不弹启动画面
        try
        {
            using var probe = new Mutex(initiallyOwned: false, Core.ShellConfig.MutexName, out _);
            if (!probe.WaitOne(0)) return false;
            probe.ReleaseMutex();
        }
        catch (AbandonedMutexException)
        {
            // 上一实例异常退出留下的废弃互斥量，本实例会接管，允许显示
        }
        catch
        {
            // 探针失败不阻止启动画面
        }

        return true;
    }

    /// <summary>
    /// 读 settings.json 里的「启动画面」开关（缺字段 / 读不出来都按开处理）。
    /// 不直接用 App.Settings：那道 Load 在 App.OnLaunched 里，比这里晚。
    /// </summary>
    private static bool ReadSplashEnabled()
    {
        try
        {
            var path = App.Settings.FilePath;
            if (!File.Exists(path)) return true;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty(nameof(AppSettings.LaunchSplashEnabled), out var value)
                && (value.ValueKind == System.Text.Json.JsonValueKind.True
                    || value.ValueKind == System.Text.Json.JsonValueKind.False))
                return value.GetBoolean();
            return true;
        }
        catch
        {
            return true;
        }
    }

    internal static void Diag(string message)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("CSH_SPLASH_DIAG"), "1", StringComparison.Ordinal)
            && !File.Exists(Path.Combine(Core.AppLog.Root, "splash-diag.flag"))) return;
        try
        {
            var dir = Core.AppLog.Root;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "splash-diag.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch { }
    }

    private static void SplashThread(byte[] png)
    {
        Diag("SplashThread start");
        IntPtr hdcScreen = IntPtr.Zero, hdcMem = IntPtr.Zero, hDib = IntPtr.Zero, oldBmp = IntPtr.Zero;
        IntPtr graphics = IntPtr.Zero, bitmap = IntPtr.Zero;
        ulong gdiplusToken = 0;
        var gdiplusStarted = false;

        try
        {
            var wndClass = new WNDCLASSW
            {
                lpfnWndProc = SplashWndProcCallback,
                hInstance = GetModuleHandleW(null),
                lpszClassName = "ClassSoftwareHubLaunchSplash",
                hCursor = LoadCursorW(IntPtr.Zero, IDC_ARROW)
            };
            RegisterClassW(ref wndClass);

            hdcScreen = GetDC(IntPtr.Zero);
            var dpi = GetDeviceCaps(hdcScreen, LOGPIXELSX);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            scale = Math.Clamp(scale, 1.0, 2.5);

            // 读 PNG 头拿原始尺寸（无需额外解码）
            var nativeW = png.Length >= 24 ? ReadBigEndianInt32(png, 16) : 0;
            var nativeH = png.Length >= 24 ? ReadBigEndianInt32(png, 20) : 0;
            if (nativeW <= 0 || nativeH <= 0) return;

            // 视觉尺寸上限 620×350 DIP，等比缩放，不裁切、不拉伸
            var maxW = 620.0 * scale;
            var maxH = 350.0 * scale;
            var fit = Math.Min(maxW / nativeW, maxH / nativeH);
            fit = Math.Min(fit, 1.0);
            var w = Math.Max(1, (int)Math.Round(nativeW * fit));
            var h = Math.Max(1, (int)Math.Round(nativeH * fit));

            var bi = new BITMAPINFO();
            bi.bmiHeader.biSize = 40;
            bi.bmiHeader.biWidth = w;
            bi.bmiHeader.biHeight = -h; // 负高度 = 自顶向下，直接匹配 GDI+ 行序
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = 0; // BI_RGB

            hdcMem = CreateCompatibleDC(hdcScreen);
            hDib = CreateDIBSection(hdcScreen, ref bi, 0, out _, IntPtr.Zero, 0);
            if (hDib == IntPtr.Zero) return;
            oldBmp = SelectObject(hdcMem, hDib);

            var startup = new GdiplusStartupInput { GdiplusVersion = 1 };
            if (GdiplusStartup(out gdiplusToken, ref startup, IntPtr.Zero) != 0) return;
            gdiplusStarted = true;

            var hGlobal = Marshal.AllocHGlobal(png.Length);
            Marshal.Copy(png, 0, hGlobal, png.Length);
            System.Runtime.InteropServices.ComTypes.IStream? stream = null;
            try
            {
                if (CreateStreamOnHGlobal(hGlobal, true, out stream) != 0) return;
                if (GdipCreateBitmapFromStream(stream, out bitmap) != 0) { Diag("GdipCreateBitmapFromStream 失败"); return; }
                if (GdipCreateFromHDC(hdcMem, out graphics) != 0) { Diag("GdipCreateFromHDC 失败"); return; }
                GdipSetInterpolationMode(graphics, 7); // HighQualityBicubic
                GdipDrawImageRectI(graphics, bitmap, 0, 0, w, h);
                Diag($"PNG 已绘制 {w}x{h} dpi={dpi}");
            }
            finally
            {
                if (stream is not null) Marshal.ReleaseComObject(stream);
            }

            var hwnd = CreateWindowExW(
                WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                "ClassSoftwareHubLaunchSplash", "",
                WS_POPUP,
                0, 0, w, h,
                IntPtr.Zero, IntPtr.Zero, wndClass.hInstance, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) { Diag("CreateWindowExW 失败"); return; }
            _hwnd = hwnd;
            Diag("窗口已创建");

            if (_dismissRequested)
            {
                PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            // 主屏居中
            var screenW = GetSystemMetrics(SM_CXSCREEN);
            var screenH = GetSystemMetrics(SM_CYSCREEN);
            var dst = new POINT { X = (screenW - w) / 2, Y = (screenH - h) / 2 };
            var size = new SIZE { CX = w, CY = h };
            var src = new POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION
            {
                BlendOp = 0,              // AC_SRC_OVER
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = 1           // AC_SRC_ALPHA
            };
            UpdateLayeredWindow(hwnd, hdcScreen, ref dst, ref size, hdcMem, ref src, 0, ref blend, ULW_ALPHA);
            ShowWindow(hwnd, SW_SHOWNA);
            Diag("窗口已显示");

            // 兜底：万一主窗口加载卡住，8 秒后自行撤掉，绝不长期占屏
            _ = Task.Delay(8000).ContinueWith(_ => Dismiss());

            Ready.Set();
            Application.RunMessageLoop();
        }
        catch (Exception ex)
        {
            Diag("异常: " + ex.Message);
            // 启动画面失败不影响主流程
        }
        finally
        {
            Ready.Set();
            _dismissed = true;
            if (graphics != IntPtr.Zero) GdipDeleteGraphics(graphics);
            if (bitmap != IntPtr.Zero) GdipDisposeImage(bitmap);
            if (gdiplusStarted) GdiplusShutdown(gdiplusToken);
            if (oldBmp != IntPtr.Zero) SelectObject(hdcMem, oldBmp);
            if (hDib != IntPtr.Zero) DeleteObject(hDib);
            if (hdcMem != IntPtr.Zero) DeleteDC(hdcMem);
            if (hdcScreen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    private static IntPtr SplashWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_CLOSE:
                Diag("WM_CLOSE");
                var destroyed = DestroyWindow(hwnd);
                Diag("DestroyWindow=" + destroyed + " err=" + Marshal.GetLastWin32Error());
                PostQuitMessage(0);
                return IntPtr.Zero;
            case WM_DESTROY:
                Diag("WM_DESTROY");
                _hwnd = IntPtr.Zero;
                PostQuitMessage(0);
                return IntPtr.Zero;
            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static int ReadBigEndianInt32(byte[] b, int offset)
        => (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];

    private static class Application
    {
        public static void RunMessageLoop()
        {
            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
    }

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const uint ULW_ALPHA = 0x00000002;
    private const int SW_SHOWNA = 8;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int LOGPIXELSX = 88;
    private static readonly IntPtr IDC_ARROW = new(32512);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static readonly WndProcDelegate SplashWndProcCallback = SplashWndProc;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSW
    {
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string? lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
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

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int CX; public int CY; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public IntPtr DebugEventCallback;
        public bool SuppressBackgroundThread;
        public bool SuppressExternalCodecs;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassW(ref WNDCLASSW lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

    [DllImport("gdiplus.dll")]
    private static extern int GdiplusStartup(out ulong token, ref GdiplusStartupInput input, IntPtr output);

    [DllImport("gdiplus.dll")]
    private static extern void GdiplusShutdown(ulong token);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(
        IntPtr hGlobal, bool fDeleteOnRelease,
        out System.Runtime.InteropServices.ComTypes.IStream ppstm);

    [DllImport("gdiplus.dll")]
    private static extern int GdipCreateBitmapFromStream(
        System.Runtime.InteropServices.ComTypes.IStream stream, out IntPtr bitmap);

    [DllImport("gdiplus.dll")]
    private static extern int GdipCreateFromHDC(IntPtr hdc, out IntPtr graphics);

    [DllImport("gdiplus.dll")]
    private static extern int GdipSetInterpolationMode(IntPtr graphics, int interpolationMode);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int width, int height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDeleteGraphics(IntPtr graphics);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDisposeImage(IntPtr image);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }
}
