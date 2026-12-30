using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 截图编辑窗：截完一块就弹这个，简单编辑 + 三个动作（复制 / 保存 / 钉图）。
///
/// 规矩（踩过的坑）：
///   · 图片**一律 1:1**（原始像素），窗口装不下就让 ScrollViewer 滚，绝不缩放、绝不铺满；
///   · 这里 **一个 ThemeResource 都不用**（本 build 里缺 key 会抛 XamlParseException 把窗口搞没）；
///   · 导出统一走 PNG（`RenderTargetBitmap` → `BitmapEncoder`）：剪贴板 / 保存 / 钉图都用它，
///     省得自己折腾 BMP 和预乘 alpha；
///   · 撤销/重做 = 增删 InkLayer 上的元素（不原地改，天生好回滚）。
/// </summary>
public sealed partial class SnipEditorWindow : Window
{
    private enum Tool
    {
        Pen,
        Marker,
        Arrow,
        Rect,
        Ellipse,
        Text,
        Number,
        Mosaic,
    }

    private enum ExportFormat
    {
        Png,
        Jpeg,
    }

    private ScreenFrame? _frame;
    private int _cropX;
    private int _cropY;
    private int _pxW;
    private int _pxH;
    private int _shotX;
    private int _shotY;
    private byte[]? _bmp;

    private double _scale = 1.0;
    private double _dipW;
    private double _dipH;

    private Tool _tool = Tool.Pen;
    private Color _color = Color.FromArgb(255, 232, 17, 35);
    private readonly List<Color> _palette = new();
    private double _thickness = 6;                       // DIP
    private int _thicknessStep = 1;                      // 0=细 1=中 2=粗

    private readonly List<UIElement> _items = new();
    private readonly List<UIElement> _redo = new();

    /// <summary>序号工具的下一个编号（2026-12-06）。撤销后会按剩下的最大号重算。</summary>
    private int _numberNext = 1;

    // 当前这一笔
    private bool _drawing;
    private Point _start;
    private Polyline? _stroke;
    private Shape? _shape;
    private bool _textPending;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _statusTimer;

    // 缩放（2026-12-28）：默认「适应窗口」，可手动放大缩小；Ctrl + 滚轮也能缩放
    private const double ZoomMin = 0.02;
    private const double ZoomMax = 4.0;
    private double _zoom = 1.0;
    private bool _fitMode = true;
    private bool _ocrBusy;

    private SnipEditorWindow()
    {
        InitializeComponent();

        InkLayer.PointerPressed += Ink_PointerPressed;
        InkLayer.PointerMoved += Ink_PointerMoved;
        InkLayer.PointerReleased += Ink_PointerReleased;
        InkLayer.PointerCaptureLost += (_, _) => _drawing = false;

        // 快捷键
        AddKey(BtUndo, VirtualKey.Z, VirtualKeyModifiers.Control);
        AddKey(BtRedo, VirtualKey.Y, VirtualKeyModifiers.Control);
        AddKey(BtCopy, VirtualKey.C, VirtualKeyModifiers.Control);
        AddKey(BtSave, VirtualKey.S, VirtualKeyModifiers.Control);

        // 窗口一窄就把「复制 / 保存 / 钉图」的文字收起，只留图标（提示仍在悬停里）：
        // 2026-12-06 Nick 报"工具栏拥挤、右侧被吞" —— 740 宽的编辑窗正好把钉图挤出去。
        RootGrid.SizeChanged += (_, _) => UpdateToolbarDensity();
        RootGrid.Loaded += (_, _) => { UpdateToolbarDensity(); if (_fitMode) ApplyFit(); };

        // 缩放：窗口变化时若还在「适应窗口」就重算；Ctrl + 滚轮缩放（2026-12-28）
        Scroller.SizeChanged += (_, _) => { if (_fitMode) ApplyFit(); };
        Scroller.PointerWheelChanged += Scroller_PointerWheelChanged;
    }

    /// <summary>
    /// 工具栏按窗口宽度换密度（2026-12-06）。宽了就带文字，窄了只留图标，
    /// 保证右边三个动作永远不会被推出可视区。
    /// </summary>
    private void UpdateToolbarDensity()
    {
        try
        {
            // 820 是实测出来的分界：不带文字时工具条约 705 DIP，加上三个二字标签约 795 DIP。
            // 所以 720 的窄窗只留图标，820 以上带文字也不会挤（2026-12-06 量过）。
            // 2026-12-28：加了缩放组与「识别文字」，估算多出约 260 DIP，分界跟着抬到 1080。
            var width = RootGrid.ActualWidth;
            var showLabels = width >= 1080;
            var v = showLabels ? Visibility.Visible : Visibility.Collapsed;
            TxtCopy.Visibility = v;
            TxtSave.Visibility = v;
            TxtPin.Visibility = v;

            // 粗细那颗的「细/中/粗」一并在窄窗收起：只留图标 + 悬停提示，
            // 否则 720 的最小窗宽下最后一个图标会被挤出可视区（2026-12-06 实测）。
            ThicknessText.Visibility = v;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:128", __ex); }
    }

    private static void AddKey(Button b, VirtualKey key, VirtualKeyModifiers mods)
    {
        b.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = key, Modifiers = mods });
    }

    /// <summary>截完一块 → 打开编辑窗（必须在 UI 线程调用）。</summary>
    /// <param name="note">
    /// 打开后显示在标题栏右侧的一句话（长截屏的"拼了几屏"就写这儿）。
    /// 留空就是不提示，跟原来一样。
    /// </param>
    public static SnipEditorWindow? Open(ScreenFrame frame, int cropX, int cropY, int cropW, int cropH,
                                         string? note = null)
    {
        try
        {
            var w = new SnipEditorWindow();
            w.Setup(frame, cropX, cropY, cropW, cropH);
            w.Activate();
            if (!string.IsNullOrWhiteSpace(note)) w.ShowNote(note);
            _ = w.AutoSaveAsync();                        // 自动存一份原图（设置里能关/能换目录）
            ScreenCapture.Log($"编辑窗已开: {cropW}x{cropH}");
            return w;
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("编辑窗打开失败: " + ex);
            return null;
        }
    }

    /// <summary>
    /// 常驻一句话提示（长截屏用）。
    ///
    /// <para>
    /// 和普通 <see cref="Status"/> 的区别：这个**不被自动保存那条消息顶掉**，
    /// 留 7 秒再自己消失 —— 长截屏的"拼了几屏 / 到没到上限"比"已自动保存"重要。
    /// </para>
    /// </summary>
    private void ShowNote(string text)
    {
        try
        {
            _stickyNote = text;
            StatusText.Text = text;
            ToolTipService.SetToolTip(StatusText, text);

            _statusTimer?.Stop();
            if (_statusTimer is not null)
            {
                _statusTimer.Interval = TimeSpan.FromSeconds(7);
                _statusTimer.Start();
                _statusTimer.Tick += (_, _) => _stickyNote = "";
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:185", __ex); }
    }

    private string _stickyNote = "";


    /// <summary>
    /// 四角圆角（最大化时退回直角）。为什么要手动设、为什么不能拿 RemoveBorder 顶上，
    /// 见 Core/WindowChrome.SetRounded 的说明 —— 这里和主窗口是同一个坑。
    /// </summary>
    private void ApplyRounded(AppWindow app)
    {
        try
        {
            var maximized = app.Presenter is OverlappedPresenter p
                            && p.State == OverlappedPresenterState.Maximized;
            Core.WindowChrome.SetRounded(WindowNative.GetWindowHandle(this), !maximized);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:203", __ex); }
    }

    private void Setup(ScreenFrame frame, int cropX, int cropY, int cropW, int cropH)
    {
        _frame = frame;
        _cropX = cropX;
        _cropY = cropY;
        _pxW = Math.Max(1, cropW);
        _pxH = Math.Max(1, cropH);
        _shotX = frame.X + cropX;
        _shotY = frame.Y + cropY;
        _bmp = ScreenCapture.ToBmp(frame, cropX, cropY, _pxW, _pxH);

        var hwnd = WindowNative.GetWindowHandle(this);
        var app = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        app.Title = $"截图编辑　{_pxW} × {_pxH}";
        app.IsShownInSwitchers = true;

        if (app.Presenter is OverlappedPresenter p)
        {
            p.IsAlwaysOnTop = true;                      // 上课时别被别的窗口压下去
            p.IsResizable = true;
            p.IsMaximizable = true;
            p.IsMinimizable = true;
        }

        // 自绘标题栏：外观我们自己的（跟应用里「常用工具」窗一个套路），拖动/阴影/圆角还是系统的。
        // 注意：根元素必须有**不透明底色**，否则 WinUI3 的内容岛不铺满会露黑底（之前就是一团黑的）。
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            TitleText.Text = $"截图编辑　{_pxW} × {_pxH}";

            var bar = app.TitleBar;
            bar.ExtendsContentIntoTitleBar = true;
            bar.PreferredHeightOption = TitleBarHeightOption.Standard;   // 32px，跟 AppTitleBar 一样高
            bar.ButtonBackgroundColor = Colors.Transparent;              // 系统按钮底透明，跟面板底色融为一体
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            UpdateCaptionColors();
            RootGrid.ActualThemeChanged += (_, _) => UpdateCaptionColors();

            // ⚠️ 上面那句 ExtendsContentIntoTitleBar 会把窗口圆角偏好按回 Default —— 2026-09-29 实测
            //    在这台 Win11 上渲染出来就是**直角**，跟"拖动/阴影/圆角还是系统的"那句注释正好相反。
            //    必须显式要一次 ROUND；这个窗口可以最大化，最大化时再退回直角（贴边窗口不该削角）。
            ApplyRounded(app);
            // 2026-12-06：系统给窗口描的那 1px 浅色边在深色标题栏上特别扎眼（Nick 的截图里就是它）。
            // 只关边框色，不动 WS_THICKFRAME —— 这窗要能拉大、能贴边。
            Core.WindowChrome.HideSystemBorder(hwnd);
            app.Changed += (_, e) =>
            {
                if (e.DidPresenterChange || e.DidSizeChange) ApplyRounded(app);
            };
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("编辑窗标题栏定制失败: " + ex.Message);
        }

        // 系统背景（云母 / 亚克力，跟着「设置」里主窗口那个选择走）：根底置空让背景透出来，
        // 工具条那行透明、图片区是 in-app 亚克力——不支持就退纯色（BackdropHost 管）。
        BackdropHost.Apply(this, RootGrid);
        ThemeHost.Apply(RootGrid);                       // 跟应用主题（分体只管常用工具浮窗）

        _scale = DpiScale();
        _dipW = _pxW / _scale;
        _dipH = _pxH / _scale;

        BaseImage.Width = _dipW;
        BaseImage.Height = _dipH;
        InkLayer.Width = _dipW;
        InkLayer.Height = _dipH;
        CanvasHost.Width = _dipW;
        CanvasHost.Height = _dipH;
        ZoomHost.Width = _dipW;
        ZoomHost.Height = _dipH;
        _zoom = 1.0;
        _fitMode = true;

        // 窗口：能装下就 1:1 摆开，装不下就按工作区开 + 里面滚（图片本身永远不缩放）
        var work = DisplayArea.Primary.WorkArea;
        var chromeH = (int)Math.Round(96 * _scale);      // 标题栏 + 工具栏
        var maxW = Math.Max(360, work.Width - (int)Math.Round(40 * _scale));
        var maxH = Math.Max(260, work.Height - chromeH - (int)Math.Round(40 * _scale));
        var winW = Math.Min(Math.Max(_pxW + (int)Math.Round(24 * _scale), (int)Math.Round(720 * _scale)), maxW);
        var winH = Math.Min(_pxH, maxH) + chromeH;
        var x = work.X + Math.Max(0, (work.Width - winW) / 2);
        var y = work.Y + Math.Max(0, (work.Height - winH) / 4);
        app.MoveAndResize(new RectInt32(x, y, winW, winH));

        BuildPalette();
        SelectTool(Tool.Pen);
        UpdateToolbarDensity();

        _statusTimer = DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(2.5);
        _statusTimer.IsRepeating = false;
        _statusTimer.Tick += (_, _) => { try { StatusText.Text = ""; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:297", __ex); } };

        _ = LoadAsync();
    }

    /// <summary>截完自动存一份原图（设置 → 常用工具里能关、能改目录，默认桌面）。</summary>
    private async Task AutoSaveAsync()
    {
        try
        {
            if (_frame is null || _bmp is null) return;
            if (!App.Settings.Current.ShotAutoSave) return;

            var path = await ShotSaver.SaveFrameAsync(_frame, _cropX, _cropY, _pxW, _pxH);
            if (string.IsNullOrEmpty(path)) return;

            var name = System.IO.Path.GetFileName(path);
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    // 长截屏的说明优先：别让"已自动保存"把它顶掉（2026-12-06）
                    if (!string.IsNullOrEmpty(_stickyNote)) return;

                    Status("已自动保存：" + name);
                    ToolTipService.SetToolTip(StatusText, path);   // 悬停看完整路径
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:324", __ex); }
            });
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("自动保存失败: " + ex.Message);
        }
    }

    /// <summary>右上角系统按钮的配色跟着深浅色走（照搬「常用工具」窗那套）。</summary>
    private void UpdateCaptionColors()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var bar = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd)).TitleBar;
            var dark = RootGrid.ActualTheme == ElementTheme.Dark;
            bar.ButtonForegroundColor = dark ? Colors.White : Windows.UI.Color.FromArgb(255, 30, 30, 30);
            bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
            bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(26, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);
            bar.ButtonPressedForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 200, 200, 200) : Windows.UI.Color.FromArgb(255, 90, 90, 90);
            bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(160, 255, 255, 255) : Windows.UI.Color.FromArgb(140, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(40, 255, 255, 255) : Windows.UI.Color.FromArgb(30, 0, 0, 0);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:348", __ex); }
    }

    private async Task LoadAsync()
    {
        try
        {
            if (_bmp is null) return;
            var img = await ScreenCapture.ToImageAsync(_bmp);
            if (img is not null) BaseImage.Source = img;
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("编辑窗载图失败: " + ex);
        }
    }

    private double DpiScale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            if (dpi > 0) return dpi / 96.0;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:372", __ex); }
        return 1.0;
    }

    // ── 工具栏 ───────────────────────────────────────────────

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag) return;
        SelectTool(tag switch
        {
            "marker" => Tool.Marker,
            "arrow" => Tool.Arrow,
            "rect" => Tool.Rect,
            "ellipse" => Tool.Ellipse,
            "text" => Tool.Text,
            "number" => Tool.Number,
            "mosaic" => Tool.Mosaic,
            _ => Tool.Pen,
        });
    }

    private void SelectTool(Tool t)
    {
        _tool = t;
        var sel = new SolidColorBrush(Color.FromArgb(60, 0, 120, 212));
        var none = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

        foreach (var (btn, own) in new (Button, Tool)[]
        {
            (BtPen, Tool.Pen), (BtMarker, Tool.Marker), (BtArrow, Tool.Arrow),
            (BtRect, Tool.Rect), (BtEllipse, Tool.Ellipse), (BtText, Tool.Text),
            (BtNumber, Tool.Number), (BtMosaic, Tool.Mosaic),
        })
        {
            var on = own == t;
            btn.Background = on ? sel : none;
            btn.BorderBrush = new SolidColorBrush(on ? Color.FromArgb(255, 0, 120, 212) : Color.FromArgb(0, 0, 0, 0));
            btn.BorderThickness = new Thickness(1);
        }
    }

    private void BuildPalette()
    {
        _palette.Clear();
        _palette.Add(Color.FromArgb(255, 232, 17, 35));    // 红
        _palette.Add(Color.FromArgb(255, 255, 140, 0));    // 橙
        _palette.Add(Color.FromArgb(255, 255, 214, 10));   // 黄
        _palette.Add(Color.FromArgb(255, 16, 185, 129));   // 绿
        _palette.Add(Color.FromArgb(255, 0, 120, 212));    // 蓝
        _palette.Add(Color.FromArgb(255, 255, 255, 255));  // 白
        _palette.Add(Color.FromArgb(255, 0, 0, 0));        // 黑

        ColorStrip.Children.Clear();

        for (var i = 0; i < _palette.Count; i++)
        {
            var c = _palette[i];

            // 2026-12-06：色块从 22 放大到 34 —— 塞进弹出面板后空间够，手指也按得准。
            var swatch = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(SwatchLine()),
                Tag = c,
            };

            Grid.SetColumn(swatch, i % 4);
            Grid.SetRow(swatch, i / 4);

            swatch.Tapped += (s, _) =>
            {
                if (s is Border sb && sb.Tag is Color cc)
                {
                    _color = cc;
                    PaintPalette();
                    try { (BtColor.Flyout as Flyout)?.Hide(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:452", __ex); }
                }
            };

            ColorStrip.Children.Add(swatch);
        }

        PaintPalette();
    }

    /// <summary>调色板小方块的描边：浅色底用黑、深色底用白，不然深色下看不见边。</summary>
    private Color SwatchLine()
        => RootGrid.ActualTheme == ElementTheme.Dark
            ? Color.FromArgb(70, 255, 255, 255)
            : Color.FromArgb(60, 0, 0, 0);

    private void PaintPalette()
    {
        foreach (var child in ColorStrip.Children)
        {
            if (child is not Border b || b.Tag is not Color c) continue;
            var isSel = c == _color;
            b.BorderThickness = new Thickness(isSel ? 3 : 2);
            b.BorderBrush = new SolidColorBrush(isSel ? Color.FromArgb(255, 0, 120, 212) : SwatchLine());
        }

        // 工具条上那颗小色块随时显示当前颜色，不用打开面板也知道用的哪支
        try
        {
            ColorDot.Background = new SolidColorBrush(_color);
            NumberBadge.BorderBrush = new SolidColorBrush(_color);
            NumberBadgeText.Foreground = new SolidColorBrush(_color);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:485", __ex); }
    }

    private void Thickness_Click(object sender, RoutedEventArgs e)
    {
        _thicknessStep = (_thicknessStep + 1) % 3;
        (_thickness, ThicknessText.Text) = _thicknessStep switch
        {
            0 => (3.0, "细"),
            2 => (11.0, "粗"),
            _ => (6.0, "中"),
        };
    }

    // ── 画 ──────────────────────────────────────────────────

    private void Ink_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_drawing || _textPending) return;
        var pt = e.GetCurrentPoint(InkLayer).Position;

        if (_tool == Tool.Text)
        {
            _ = PromptTextAsync(pt);
            return;
        }

        // 序号：单击就落一个数字，不进入拖拽（2026-12-06）。触屏点一下也成立。
        if (_tool == Tool.Number)
        {
            AddNumberBadge(pt);
            e.Handled = true;
            return;
        }

        _drawing = true;
        _start = pt;
        try { InkLayer.CapturePointer(e.Pointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:522", __ex); }

        var brush = new SolidColorBrush(_color);

        switch (_tool)
        {
            case Tool.Pen:
            case Tool.Marker:
                _stroke = new Polyline
                {
                    Stroke = brush,
                    StrokeThickness = _tool == Tool.Marker ? _thickness * 3 : _thickness,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Opacity = _tool == Tool.Marker ? 0.32 : 1.0,
                };
                _stroke.Points.Add(pt);
                InkLayer.Children.Add(_stroke);
                break;

            case Tool.Arrow:
                _stroke = new Polyline
                {
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };
                _stroke.Points.Add(pt);
                _stroke.Points.Add(pt);
                InkLayer.Children.Add(_stroke);
                break;

            case Tool.Rect:
                _shape = new Rectangle { Stroke = brush, StrokeThickness = _thickness, Fill = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)) };
                InkLayer.Children.Add(_shape);
                break;

            case Tool.Ellipse:
                _shape = new Ellipse { Stroke = brush, StrokeThickness = _thickness, Fill = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)) };
                InkLayer.Children.Add(_shape);
                break;

            case Tool.Mosaic:
                _shape = new Rectangle
                {
                    Stroke = new SolidColorBrush(Color.FromArgb(255, 80, 80, 80)),
                    StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(56, 0, 0, 0)),
                };
                InkLayer.Children.Add(_shape);
                break;
        }

        e.Handled = true;
    }

    private void Ink_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_drawing) return;
        var pt = e.GetCurrentPoint(InkLayer).Position;

        if (_stroke is not null)
        {
            if (_tool == Tool.Arrow)
            {
                UpdateArrow(_stroke, _start, pt);
            }
            else
            {
                _stroke.Points.Add(pt);
            }
        }
        else if (_shape is not null)
        {
            PlaceRect(_shape, new Rect(
                Math.Min(_start.X, pt.X), Math.Min(_start.Y, pt.Y),
                Math.Abs(pt.X - _start.X), Math.Abs(pt.Y - _start.Y)));
        }

        e.Handled = true;
    }

    private void Ink_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        try { InkLayer.ReleasePointerCapture(e.Pointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:612", __ex); }

        var end = e.GetCurrentPoint(InkLayer).Position;
        var moved = Math.Abs(end.X - _start.X) + Math.Abs(end.Y - _start.Y);

        if (_stroke is not null)
        {
            // 点一下没动 → 不要这一笔
            if (moved < 3) InkLayer.Children.Remove(_stroke);
            else Commit(_stroke);
            _stroke = null;
        }
        else if (_shape is not null)
        {
            var rect = new Rect(
                Math.Min(_start.X, end.X), Math.Min(_start.Y, end.Y),
                Math.Abs(end.X - _start.X), Math.Abs(end.Y - _start.Y));

            if (rect.Width < 3 || rect.Height < 3 || moved < 3)
            {
                InkLayer.Children.Remove(_shape);
            }
            else if (_tool == Tool.Mosaic)
            {
                InkLayer.Children.Remove(_shape);        // 换成一格一格的颜色块
                AddMosaic(rect);
            }
            else
            {
                Commit(_shape);
            }

            _shape = null;
        }

        e.Handled = true;
    }

    private void Commit(UIElement el)
    {
        _items.Add(el);
        _redo.Clear();
    }

    private static void UpdateArrow(Polyline line, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        line.Points.Clear();
        if (len < 1)
        {
            line.Points.Add(a);
            line.Points.Add(b);
            return;
        }

        var ux = dx / len;
        var uy = dy / len;
        var head = Math.Clamp(len * 0.22, 9, 26);
        var hx = b.X - ux * head;
        var hy = b.Y - uy * head;
        var px = -uy * head * 0.45;
        var py = ux * head * 0.45;

        line.Points.Add(a);
        line.Points.Add(b);
        line.Points.Add(new Point(hx + px, hy + py));
        line.Points.Add(b);
        line.Points.Add(new Point(hx - px, hy - py));
    }

    private static void PlaceRect(Shape shape, Rect r)
    {
        Canvas.SetLeft(shape, r.X);
        Canvas.SetTop(shape, r.Y);
        shape.Width = Math.Max(0, r.Width);
        shape.Height = Math.Max(0, r.Height);
    }

    /// <summary>马赛克：按"截图原始像素"取色，一格一格铺（格数封顶，别造出几万个元素）。</summary>
    private void AddMosaic(Rect rDip)
    {
        var frame = _frame;
        if (frame is null) return;

        var x0 = Math.Clamp((int)Math.Round(rDip.X * _scale), 0, _pxW);
        var y0 = Math.Clamp((int)Math.Round(rDip.Y * _scale), 0, _pxH);
        var x1 = Math.Clamp((int)Math.Round((rDip.X + rDip.Width) * _scale), 0, _pxW);
        var y1 = Math.Clamp((int)Math.Round((rDip.Y + rDip.Height) * _scale), 0, _pxH);

        var w = x1 - x0;
        var h = y1 - y0;
        if (w < 4 || h < 4) return;

        var block = 10;
        while ((long)(w / block + 1) * (h / block + 1) > 1200 && block < 80) block *= 2;

        var group = new Canvas();
        var stride = frame.Width * 4;

        for (var by = y0; by < y1; by += block)
        {
            for (var bx = x0; bx < x1; bx += block)
            {
                var bw = Math.Min(block, x1 - bx);
                var bh = Math.Min(block, y1 - by);

                long r = 0, g = 0, bl = 0;
                var n = 0;
                for (var y = by; y < by + bh; y++)
                {
                    for (var x = bx; x < bx + bw; x++)
                    {
                        var i = (_cropY + y) * stride + (_cropX + x) * 4;
                        if (i < 0 || i + 2 >= frame.Bgra.Length) continue;
                        bl += frame.Bgra[i];
                        g += frame.Bgra[i + 1];
                        r += frame.Bgra[i + 2];
                        n++;
                    }
                }

                if (n == 0) continue;
                var col = Color.FromArgb(255, (byte)(r / n), (byte)(g / n), (byte)(bl / n));
                var cell = new Rectangle { Width = bw / _scale, Height = bh / _scale, Fill = new SolidColorBrush(col) };
                Canvas.SetLeft(cell, bx / _scale);
                Canvas.SetTop(cell, by / _scale);
                group.Children.Add(cell);
            }
        }

        InkLayer.Children.Add(group);
        Commit(group);
    }

    private async Task PromptTextAsync(Point at)
    {
        _textPending = true;
        try
        {
            var box = new TextBox { PlaceholderText = "输入文字", AcceptsReturn = false, Width = 260 };
            var dlg = new ContentDialog
            {
                        RequestedTheme = (App.MainWindow?.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default,
                XamlRoot = RootGrid.XamlRoot,
                Title = "添加文字",
                Content = box,
                PrimaryButtonText = "添加",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };

            var res = await dlg.ShowAsync();
            var text = box.Text?.Trim();
            if (res != ContentDialogResult.Primary || string.IsNullOrEmpty(text)) return;

            var tb = new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(_color),
                FontSize = 10 + _thickness * 1.6,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            };
            Canvas.SetLeft(tb, at.X);
            Canvas.SetTop(tb, Math.Max(0, at.Y - 12));
            InkLayer.Children.Add(tb);
            Commit(tb);
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("文字失败: " + ex.Message);
        }
        finally
        {
            _textPending = false;
        }
    }

    // ── 撤销 / 重做 / 清除 ────────────────────────────────────

    /// <summary>
    /// 序号工具：落一个带数字的圆点，编号自动递增（2026-12-06）。
    /// 讲题时最常用的就是"第一步圈这里、第二步圈那里"，比自己写 1、2、3 快。
    /// ⚠️ 序号存在元素的 <c>Tag</c> 上，撤销之后要重算下一个号，否则会出现 1、2、4 这种断号。
    /// </summary>
    private void AddNumberBadge(Point at)
    {
        const double diameter = 26;

        var badge = new Border
        {
            Width = diameter,
            Height = diameter,
            CornerRadius = new CornerRadius(diameter / 2),
            Background = new SolidColorBrush(_color),
            BorderThickness = new Thickness(1.5),
            BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
            Tag = _numberNext,
            Child = new TextBlock
            {
                Text = _numberNext.ToString(),
                Foreground = new SolidColorBrush(Luminance(_color) > 0.6 ? Colors.Black : Colors.White),
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        Canvas.SetLeft(badge, Math.Clamp(at.X - diameter / 2, 0, Math.Max(0, _dipW - diameter)));
        Canvas.SetTop(badge, Math.Clamp(at.Y - diameter / 2, 0, Math.Max(0, _dipH - diameter)));
        InkLayer.Children.Add(badge);
        Commit(badge);

        _numberNext++;
    }

    /// <summary>选中色的亮度（0–1），决定序号里的数字用黑还是白 —— 黄色底上白字看不清。</summary>
    private static double Luminance(Color c)
        => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    private void RecountNumbers()
    {
        var max = 0;
        foreach (var el in _items)
        {
            if (el is Border { Tag: int n }) max = Math.Max(max, n);
        }

        _numberNext = max + 1;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) return;
        var last = _items[^1];
        _items.RemoveAt(_items.Count - 1);
        InkLayer.Children.Remove(last);
        _redo.Add(last);
        RecountNumbers();
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (_redo.Count == 0) return;
        var el = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        InkLayer.Children.Add(el);
        _items.Add(el);
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        InkLayer.Children.Clear();
        _items.Clear();
        _redo.Clear();
        _numberNext = 1;
        Status("已清除所有标注");
    }

    // ── 缩放（2026-12-28）────────────────────────────────────

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(1 / 1.25);

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(1.25);

    private void ZoomFit_Click(object sender, RoutedEventArgs e) => ApplyFit();

    private void ZoomBy(double factor)
    {
        var z = Math.Clamp(_zoom * factor, ZoomMin, ZoomMax);
        ApplyZoom(z, fitMode: false);
    }

    /// <summary>适应窗口：不放大原始像素，只缩小到能看全；窗口太小时按比例缩。</summary>
    private void ApplyFit()
    {
        try
        {
            var vw = Scroller.ActualWidth;
            var vh = Scroller.ActualHeight;
            if (vw < 24 || vh < 24 || _dipW <= 0 || _dipH <= 0) return;

            var z = Math.Min(vw / _dipW, vh / _dipH);
            z = Math.Min(1.0, z);
            ApplyZoom(Math.Max(ZoomMin, z), fitMode: true);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:ApplyFit", __ex); }
    }

    private void ApplyZoom(double z, bool fitMode)
    {
        _zoom = Math.Clamp(z, ZoomMin, ZoomMax);
        _fitMode = fitMode;
        CanvasScale.ScaleX = _zoom;
        CanvasScale.ScaleY = _zoom;
        ZoomHost.Width = Math.Max(1, _dipW * _zoom);
        ZoomHost.Height = Math.Max(1, _dipH * _zoom);
        TxtZoom.Text = $"{Math.Round(_zoom * 100)}%";
    }

    /// <summary>Ctrl + 滚轮缩放：以指针在画布上的位置为锚点，缩放后滚回原处。</summary>
    private void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if ((e.KeyModifiers & VirtualKeyModifiers.Control) == 0) return;

        var pt = e.GetCurrentPoint(Scroller);
        var delta = pt.Properties.MouseWheelDelta;
        if (delta == 0) return;

        e.Handled = true;

        var anchor = pt.Position;
        var oldZoom = _zoom;
        var newZoom = Math.Clamp(oldZoom * (delta > 0 ? 1.15 : 1 / 1.15), ZoomMin, ZoomMax);
        if (Math.Abs(newZoom - oldZoom) < 1e-6) return;

        var contentX = (Scroller.HorizontalOffset + anchor.X) / oldZoom;
        var contentY = (Scroller.VerticalOffset + anchor.Y) / oldZoom;

        ApplyZoom(newZoom, fitMode: false);
        Scroller.UpdateLayout();
        Scroller.ChangeView(contentX * newZoom - anchor.X, contentY * newZoom - anchor.Y, null);
    }

    // ── 文字识别（2026-12-28）────────────────────────────────

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrBusy) return;
        _ocrBusy = true;
        BtOcr.IsEnabled = false;
        Status("正在识别文字");
        try
        {
            var png = await ComposeAsync();
            if (png is null) { Status("合成失败"); return; }

            var outcome = await OcrService.RecognizeAsync(png);
            if (!outcome.Ok)
            {
                await ShowOcrDialogAsync("文字识别", outcome.Message, canCopy: false);
                return;
            }
            if (string.IsNullOrWhiteSpace(outcome.Text))
            {
                await ShowOcrDialogAsync("文字识别", "未识别到文字", canCopy: false);
                return;
            }

            await ShowOcrDialogAsync("识别结果", outcome.Text, canCopy: true);
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("文字识别失败: " + ex);
            Status("文字识别失败");
        }
        finally
        {
            _ocrBusy = false;
            BtOcr.IsEnabled = true;
        }
    }

    private async Task ShowOcrDialogAsync(string title, string text, bool canCopy)
    {
        try
        {
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinWidth = 480,
                MaxWidth = 620,
                MaxHeight = 360,
                FontSize = 13,
            };
            var dlg = new ContentDialog
            {
                RequestedTheme = (this.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
                XamlRoot = RootGrid.XamlRoot,
                Title = title,
                Content = box,
                PrimaryButtonText = canCopy ? "复制文字" : "",
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Primary,
            };

            var res = await dlg.ShowAsync();
            if (canCopy && res == ContentDialogResult.Primary)
            {
                var dp = new DataPackage();
                dp.SetText(text);
                Clipboard.SetContent(dp);
                Status("已复制识别文字");
            }
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("识别结果弹窗失败: " + ex.Message);
        }
    }

    // ── 三个动作 ─────────────────────────────────────────────

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var png = await ComposeAsync();
            if (png is null) { Status("合成失败"); return; }
            await ScreenCapture.CopyToClipboardAsync(png);
            Status("已复制到剪贴板");
            ScreenCapture.Log($"编辑窗：已复制 {_pxW}x{_pxH}");
        }
        catch (Exception ex)
        {
            Status("复制失败");
            ScreenCapture.Log("复制失败: " + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
            picker.FileTypeChoices.Add("JPEG 图片", new List<string> { ".jpg" });
            picker.SuggestedFileName = $"截图_{DateTime.Now:yyyyMMdd_HHmmss}";

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var ext = System.IO.Path.GetExtension(file.Name).ToLowerInvariant();
            var format = ext is ".jpg" or ".jpeg" ? ExportFormat.Jpeg : ExportFormat.Png;
            var data = await ComposeAsync(format);
            if (data is null) { Status("合成失败"); return; }

            await FileIO.WriteBytesAsync(file, data);
            Status("已保存：" + file.Name);
            ScreenCapture.Log($"编辑窗：已保存（{(format == ExportFormat.Jpeg ? "JPEG" : "PNG")}） {file.Path}");
        }
        catch (Exception ex)
        {
            Status("保存失败");
            ScreenCapture.Log("保存失败: " + ex.Message);
        }
    }

    private async void Pin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var png = await ComposeAsync();
            if (png is null) { Status("合成失败"); return; }
            StickerWindow.Pin(png, _shotX, _shotY, _pxW, _pxH);
            ScreenCapture.Log($"编辑窗：已钉图 {_pxW}x{_pxH}");
            Close();
        }
        catch (Exception ex)
        {
            Status("钉图失败");
            ScreenCapture.Log("钉图失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 把「底图 + 标注」合成成图片（按物理像素 1:1 输出，默认 PNG，可选 JPEG）。
    /// 渲染前把缩放临时归 1，导出结果不受窗口当前缩放影响（2026-12-28）。
    /// </summary>
    private async Task<byte[]?> ComposeAsync(ExportFormat format = ExportFormat.Png)
    {
        try
        {
            var status = StatusText.Text;
            StatusText.Text = "";                        // 别把状态字也照进去

            var sx = CanvasScale.ScaleX;
            var sy = CanvasScale.ScaleY;
            CanvasScale.ScaleX = 1;
            CanvasScale.ScaleY = 1;

            byte[] bytes;
            int w, h;
            try
            {
                var rtb = new RenderTargetBitmap();
                await rtb.RenderAsync(CanvasHost);
                var buf = await rtb.GetPixelsAsync();
                w = rtb.PixelWidth;
                h = rtb.PixelHeight;
                bytes = new byte[buf.Length];
                using (var dr = DataReader.FromBuffer(buf))
                {
                    dr.ReadBytes(bytes);
                }
            }
            finally
            {
                CanvasScale.ScaleX = sx;
                CanvasScale.ScaleY = sy;
                StatusText.Text = status;
            }

            using var ras = new InMemoryRandomAccessStream();
            BitmapEncoder enc;
            if (format == ExportFormat.Jpeg)
            {
                var props = new List<KeyValuePair<string, BitmapTypedValue>>
                {
                    new("ImageQuality", new BitmapTypedValue(0.9f, PropertyType.Single)),
                };
                enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, ras, props);
                enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, bytes);
            }
            else
            {
                enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
                enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)w, (uint)h, 96, 96, bytes);
            }
            await enc.FlushAsync();

            var outBytes = new byte[ras.Size];
            using (var dr2 = new DataReader(ras.GetInputStreamAt(0)))
            {
                await dr2.LoadAsync((uint)ras.Size);
                dr2.ReadBytes(outBytes);
            }

            return outBytes;
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("合成失败: " + ex);
            return null;
        }
    }

    private void Status(string text)
    {
        try
        {
            StatusText.Text = text;
            _statusTimer?.Start();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SnipEditorWindow", "Views/SnipEditorWindow.xaml.cs:984", __ex); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
