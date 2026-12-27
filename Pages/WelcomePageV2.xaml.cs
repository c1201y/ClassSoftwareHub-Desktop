using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Updating;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 主页新版（v1.3 开发清单 12–16，2026-12-20；同日按 Nick 截图反馈多轮收敛）。
/// 仅在「Mercury 前瞻功能 → 主页新版」打开时由 <see cref="ShellPage"/> 路由进来；
/// 旧 <see cref="WelcomePage"/> 保持冻结不动。打开本页不发起更新检查，只有点更新状态项才联网。
/// </summary>
public sealed partial class WelcomePageV2 : Page
{
    /// <summary>官网（独立官网，Nick 2026-12-20 指定带 www 与 #/ 的地址）。</summary>
    private const string OfficialSiteUrl = "https://www.classsoftwarehub.cn/#/";

    /// <summary>网页版（Web 应用，与官网是两回事；与官网 copy.ts 的「网页版 · 线路一」同址）。</summary>
    private const string WebAppUrl = "https://classsoftwarehub.cn/";

    private const double BodyRightWidth = 360;

    /// <summary>低于此宽度：双栏上下堆叠。</summary>
    private const double NarrowThreshold = 860;

    /// <summary>低于此宽度：系统信息两列改上下。</summary>
    private const double SystemStackThreshold = 700;

    /// <summary>低于此宽度：快速开始由 2 列降为 1 列。</summary>
    private const double QuickColsSwitch = 560;

    private const int RecommendIntervalSeconds = 8;
    private const int RecommendCount = 8;

    /// <summary>交错轮换：相邻两行换内容的间隔（毫秒）。</summary>
    private const int RecommendStaggerMs = 65;

    /// <summary>
    /// Hero 整张图（dv1.2.png，2144×1024）按 Hero 高度等比缩放、右对齐并略向左留边，⛔ 不裁切。
    /// 左侧与其余余量一律 #C4A292 实色填充（不采样压暗，Nick 2026-12-20 定）；
    /// 图左右两缘叠同色水平渐变融入填充。做法对照图吧工具箱（luolangaga/tubatools）DashboardPage。
    /// </summary>
    // 默认按当前内嵌图（Sirius.png，2144×1024）的尺寸；图片加载完成后由 ImageOpened 更新为实际像素尺寸
    private double _heroSourceWidth = 2144;
    private double _heroSourceHeight = 1024;
    private const double HeroHeightMin = 230;
    private const double HeroHeightMax = 320;
    private const double HeroHeightRatio = 3.7;

    /// <summary>图片距离右缘的最大留边（DIP），「稍微往左一点点」，右侧露出 #C4A292 填充。</summary>
    private const double HeroRightOffsetMax = 64;
    private const double HeroRightOffsetRatio = 0.045;

    private static readonly Windows.UI.Color HeroTintColor = Windows.UI.Color.FromArgb(255, 0xC4, 0xA2, 0x92);
    private static readonly Windows.UI.Color HeroTintClear = Windows.UI.Color.FromArgb(0, 0xC4, 0xA2, 0x92);

    /// <summary>快速开始保留下来的 6 项（Nick 2026-12-20 砍项：下掉的进「推荐页面」卡）。</summary>
    private static readonly (string Tag, string Title, string Subtitle, string Glyph)[] EntryDefs =
    {
        ("apps", "下载首页", "浏览并下载常用软件", "\uE896"),
        ("sidebar", "侧边布局", "调整侧边栏的位置与模式", "\uE8A0"),
        ("docs", "电教指南库", "电脑维护与使用技巧的图文教程", "\uE8A5"),
        ("hubai", "Hub AI", "查看本机状况并给出建议", "\uE8BD"),
        ("feedback", "反馈中心", "问题与建议都写在这里", "\uE939"),
        ("settings", "设置", "更新、内容源与外观", "\uE713"),
    };

    /// <summary>「推荐页面」固定池底（Win11 推荐设置式）：每次进入主页再补入工具页一起随机抽 5 项。</summary>
    private static readonly (string Tag, string Title, string Subtitle, string Glyph)[] MoreEntryPoolBase =
    {
        ("tools-classroom", "课堂工具", "抽号、计时、时钟与学科工具", "\uE71D"),
        ("tools-utility", "实用工具", "二维码、Markdown 与图片取色", "\uE8B7"),
        ("tools-system", "系统工具", "取色、编码、关机与磁盘空间", "\uE945"),
        ("function-plot", "函数图像", "函数曲线、圆锥曲线与几何作图", "\uE9D2"),
        ("submit", "提交软件", "把手上的软件推给更多同学", "\uE898"),
    };

    /// <summary>本次进入主页随机抽中的 5 个推荐页面。</summary>
    private List<(string Tag, string Title, string Subtitle, string Glyph)> _morePicks = new();

    /// <summary>推荐应用列表里的一行（控件创建一次，换批时只改内容）。</summary>
    private sealed class RecommendRow
    {
        public Button Button = null!;
        public Grid Content = null!;
        public Image IconImage = null!;
        public Border LetterTile = null!;
        public TextBlock LetterText = null!;
        public TextBlock NameText = null!;
        public TextBlock MetaText = null!;
        public TranslateTransform Slide = null!;
        public SoftwareApp? App;
    }

    private bool _pageActive;
    private bool _responsiveReady;
    private bool _narrow;
    private bool _sysStacked;
    private int _quickCols = -1;

    // 更新状态（全部本地字段 + UpdateNotice；打开页面不发请求）
    private bool _checkingUpdate;
    private bool _updating;
    private bool _updatingInstalling;
    private bool _checkFailed;
    private bool _updateFailed;
    private bool _flowFailed;
    private bool? _lastCheckFoundUpdate;
    private UpdateRelease? _activeRelease;
    private UpdateRelease? _failedRelease;

    // 问候
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _greetingTimer;

    // 推荐应用（8 行列表，每 15 秒换下一批，逐行错开替换）
    private int _recommendSeed;
    private List<SoftwareApp> _recommendQueue = new();
    private List<SoftwareApp> _recommendPicks = new();
    private readonly List<RecommendRow> _recommendRows = new();
    private int _recommendCursor;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _recommendTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _staggerTimer;
    private int _staggerIndex;
    private bool _recommendPointerOver;
    private bool _recommendFocused;
    private bool _recommendBusy;

    // 系统信息缓存（主题切换时重刷颜色）
    private IReadOnlyList<SystemInfo.InfoLine>? _hardwareLines;
    private IReadOnlyList<SystemInfo.InfoLine>? _systemLines;

    public WelcomePageV2()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) =>
        {
            if (!_pageActive) return;
            BuildQuickEntries();
            BuildMoreEntries();
            BuildQuickLinks();
            RenderRecommendRows(_recommendPicks);
            RefreshSystemInfoColors();
            RefreshUpdateUi();
        };
    }

    // ── 生命周期 ─────────────────────────────────────────────

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _pageActive = true;
        _recommendSeed = Random.Shared.Next();

        App.Content.Changed -= OnContentChanged;
        App.Content.Changed += OnContentChanged;
        UpdateNotice.Changed -= OnUpdateNoticeChanged;
        UpdateNotice.Changed += OnUpdateNoticeChanged;

        BuildHero();
        StartGreetingTimer();
        PickMoreEntries();
        BuildQuickEntries();
        BuildMoreEntries();
        BuildQuickLinks();
        BuildRecommendations();
        RefreshUpdateUi();
        ApplyResponsiveLayout(RootPanel.ActualWidth);
        LayoutHeroArt();
        ApplyHeroOpacityMask();

        _ = LoadNoticesAsync();
        _ = LoadSystemInfoAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _pageActive = false;

        App.Content.Changed -= OnContentChanged;
        UpdateNotice.Changed -= OnUpdateNoticeChanged;

        _greetingTimer?.Stop();
        _recommendTimer?.Stop();
        _staggerTimer?.Stop();
        _staggerIndex = 0;
        _recommendBusy = false;
        _recommendPicks = new List<SoftwareApp>();
        _recommendPointerOver = false;
        _recommendFocused = false;

        ClearRecommendRows();

        // 清掉子视觉树，避免页面被 Frame 缓存期间仍握着整页实例（与旧首页 2026-12-19 的修法一致）
        NoticeHost.Children.Clear();
        NoticeHost.Visibility = Visibility.Collapsed;
        QuickEntryGrid.Children.Clear();
        QuickEntryGrid.RowDefinitions.Clear();
        QuickEntryGrid.ColumnDefinitions.Clear();
        MoreEntriesList.Children.Clear();
        MoreEntriesList.RowDefinitions.Clear();
        LinksGrid.Children.Clear();
        LinksGrid.ColumnDefinitions.Clear();
        HardwareList.Children.Clear();
        SystemList.Children.Clear();
        HeroArt.Source = null;
        HeroLeftBlend.Background = null;
        HeroRightBlend.Background = null;
        TeardownHeroOpacityMask();
    }

    // ── Hero 底部渐隐（照 microsoft/WinUI-Gallery 的 OpacityMaskView 做法，Composition MaskBrush） ──

    private bool _heroMaskApplied;

    /// <summary>
    /// 给 HeroBackdropHost 挂一个 Composition SpriteVisual：内容 = HeroBackdrop 的渲染面，蒙版 = HeroMask 的渲染面
    /// （MaskBrush 按蒙版 alpha 取样）。原 HeroBackdrop / HeroMask 视觉置透明，由 SpriteVisual 代替渲染。
    /// 这样底部渐隐透出的是窗口自己的 Mica / 页面背景，而不是一块固定底色。
    /// 参考：microsoft/WinUI-Gallery HomePageHeader.xaml + Controls/OpacityMaskView.xaml.cs（MIT）。
    /// </summary>
    private void ApplyHeroOpacityMask()
    {
        if (_heroMaskApplied) return;
        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(HeroRoot).Compositor;
            var brush = compositor.CreateMaskBrush();
            brush.Source = CaptureVisualBrush(HeroBackdrop);
            brush.Mask = CaptureVisualBrush(HeroMask);

            var sprite = compositor.CreateSpriteVisual();
            sprite.RelativeSizeAdjustment = System.Numerics.Vector2.One;
            sprite.Brush = brush;
            ElementCompositionPreview.SetElementChildVisual(HeroBackdropHost, sprite);
            _heroMaskApplied = true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("home", "Pages/WelcomePageV2.xaml.cs:ApplyHeroOpacityMask", ex);
            // Composition 失败就还原成普通渲染：至少 Hero 不是空白，遮罩层也不能露出来
            HeroMaskHost.Visibility = Visibility.Collapsed;
            ElementCompositionPreview.GetElementVisual(HeroBackdrop).Opacity = 1;
        }
    }

    private void TeardownHeroOpacityMask()
    {
        if (!_heroMaskApplied) return;
        _heroMaskApplied = false;
        try
        {
            ElementCompositionPreview.SetElementChildVisual(HeroBackdropHost, null);
            ElementCompositionPreview.GetElementVisual(HeroBackdrop).Opacity = 1;
            ElementCompositionPreview.GetElementVisual(HeroMask).Opacity = 1;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("home", "Pages/WelcomePageV2.xaml.cs:TeardownHeroOpacityMask", ex);
        }
    }

    /// <summary>把元素的渲染结果接成 Composition 笔刷（自跟进尺寸），并把原元素视觉隐藏。</summary>
    private static CompositionBrush CaptureVisualBrush(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;

        var surface = compositor.CreateVisualSurface();
        surface.SourceVisual = visual;
        var followSize = compositor.CreateExpressionAnimation("visual.Size");
        followSize.SetReferenceParameter("visual", visual);
        surface.StartAnimation(nameof(CompositionVisualSurface.SourceSize), followSize);

        var brush = compositor.CreateSurfaceBrush(surface);
        visual.Opacity = 0;
        return brush;
    }

    private void OnContentChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnContentChanged);
            return;
        }
        if (!_pageActive) return;

        BuildQuickLinks();
        BuildRecommendations();
    }

    private void OnUpdateNoticeChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnUpdateNoticeChanged);
            return;
        }
        if (!_pageActive || _checkingUpdate || _updating) return;
        RefreshUpdateUi();
    }

    // ── 响应式 ──────────────────────────────────────────────

    private void RootPanel_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyResponsiveLayout(e.NewSize.Width);

    private void HeroRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        => LayoutHeroArt();

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0) return;

        var narrow = width < NarrowThreshold;
        var sysStack = width < SystemStackThreshold;
        var cols = width >= QuickColsSwitch ? 2 : 1;

        if (cols != _quickCols)
        {
            _quickCols = cols;
            BuildQuickEntries();
        }

        if (_responsiveReady && narrow == _narrow && sysStack == _sysStacked) return;
        _responsiveReady = true;
        _narrow = narrow;
        _sysStacked = sysStack;

        if (narrow)
        {
            BodyGrid.ColumnDefinitions[1].Width = new GridLength(0);
            Grid.SetColumn(RightColumn, 0);
            Grid.SetRow(RightColumn, 1);
            RightColumn.Margin = new Thickness(0, 20, 0, 0);
            Grid.SetColumn(LeftColumn, 0);
            Grid.SetRow(LeftColumn, 0);
        }
        else
        {
            BodyGrid.ColumnDefinitions[1].Width = new GridLength(BodyRightWidth);
            Grid.SetColumn(RightColumn, 1);
            Grid.SetRow(RightColumn, 0);
            RightColumn.Margin = new Thickness(0);
            Grid.SetColumn(LeftColumn, 0);
            Grid.SetRow(LeftColumn, 0);
        }

        // 状态项行：够宽时右对齐横排并上移压到 Hero 底部渐隐区；窄时靠左竖排且不压图（避免文字叠在图上）
        if (width < 760)
        {
            HeroStatusRow.Orientation = Orientation.Vertical;
            HeroStatusRow.HorizontalAlignment = HorizontalAlignment.Left;
            HeroStatusRow.Spacing = 4;
            HeroStatusRow.Margin = new Thickness(20, 8, 0, 0);
        }
        else
        {
            HeroStatusRow.Orientation = Orientation.Horizontal;
            HeroStatusRow.HorizontalAlignment = HorizontalAlignment.Right;
            HeroStatusRow.Spacing = 20;
            HeroStatusRow.Margin = new Thickness(0, -42, 0, 0);
        }

        if (sysStack)
        {
            SystemInfoGrid.ColumnDefinitions[1].Width = new GridLength(0);
            Grid.SetColumn(SystemGroup, 0);
            Grid.SetRow(SystemGroup, 1);
            Grid.SetColumn(HardwareGroup, 0);
            Grid.SetRow(HardwareGroup, 0);
        }
        else
        {
            SystemInfoGrid.ColumnDefinitions[1].Width = new GridLength(0.82, GridUnitType.Star);
            Grid.SetColumn(SystemGroup, 1);
            Grid.SetRow(SystemGroup, 0);
            Grid.SetColumn(HardwareGroup, 0);
            Grid.SetRow(HardwareGroup, 0);
        }
    }

    // ── Hero ────────────────────────────────────────────────

    private void BuildHero()
    {
        HeroVersionText.Text = $"版本 {ShellConfig.VersionPrefix}{ShellConfig.DisplayVersion} · Sirius";
        RefreshGreeting();
        ApplyHeroTint();
        _ = LoadHeroBackgroundAsync();
    }

    /// <summary>
    /// Hero 高度随窗宽缩放（图吧工具箱同款：宽 / 3.7，230–320）；整图按比例缩放、不裁切，
    /// 右对齐并略向左留边（右侧露出 #C4A292）。左右两缘混合层与图片同宽/同高/同留边。
    /// </summary>
    private void LayoutHeroArt()
    {
        var w = HeroRoot.ActualWidth;
        if (w <= 0) return;

        var h = Math.Clamp(w / HeroHeightRatio, HeroHeightMin, HeroHeightMax);
        if (double.IsNaN(HeroRoot.Height) || Math.Abs(HeroRoot.Height - h) > 0.5)
            HeroRoot.Height = h;

        var offset = Math.Min(HeroRightOffsetMax, w * HeroRightOffsetRatio);
        var aspect = _heroSourceWidth / _heroSourceHeight;
        double artW, artH;
        if (w - offset >= h * aspect)
        {
            artW = h * aspect;
            artH = h;
        }
        else
        {
            artW = Math.Max(0, w - offset);
            artH = artW / aspect;
        }

        var align = artH < h - 0.5 ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        var margin = new Thickness(0, 0, offset, 0);

        HeroArt.Width = artW;
        HeroArt.Height = artH;
        HeroArt.VerticalAlignment = align;
        HeroArt.Margin = margin;

        HeroLeftBlend.Width = artW;
        HeroLeftBlend.Height = artH;
        HeroLeftBlend.VerticalAlignment = align;
        HeroLeftBlend.Margin = margin;

        HeroRightBlend.Width = Math.Min(80, artW * 0.12);
        HeroRightBlend.Height = artH;
        HeroRightBlend.VerticalAlignment = align;
        HeroRightBlend.Margin = margin;
    }

    private async Task LoadHeroBackgroundAsync()
    {
        try
        {
            var path = EmbeddedAssets.ExtractToCache("dv1.2.png", "banner.png");
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return;

            // ⚠️ DecodePixel 必须在 UriSource 之前设置（2026-12-19 已踩过）
            var bmp = new BitmapImage { UriSource = new Uri(path) };
            bmp.ImageOpened += (_, _) =>
            {
                if (bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
                {
                    _heroSourceWidth = bmp.PixelWidth;
                    _heroSourceHeight = bmp.PixelHeight;
                }
                LayoutHeroArt();
                App.NotifyFirstScreenReady();
            };
            HeroArt.Source = bmp;
            LayoutHeroArt();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("home", "Pages/WelcomePageV2.xaml.cs:LoadHeroBackgroundAsync", ex);
        }
    }

    /// <summary>
    /// 填充色固定 #C4A292（Nick 2026-12-20 定：不压暗、不采样，文字用白色）。
    /// 图左缘：同色(不透明) → 透明（前 6% 实色接住左侧填充，34% 处全透）；
    /// 图右缘：透明 → 同色，接住图片右侧留边露出的填充色。
    /// </summary>
    private void ApplyHeroTint()
    {
        HeroTintBase.Background = new SolidColorBrush(HeroTintColor);

        var left = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0.5), EndPoint = new Windows.Foundation.Point(1, 0.5) };
        left.GradientStops.Add(new GradientStop { Color = HeroTintColor, Offset = 0 });
        left.GradientStops.Add(new GradientStop { Color = HeroTintColor, Offset = 0.06 });
        left.GradientStops.Add(new GradientStop { Color = HeroTintClear, Offset = 0.34 });
        HeroLeftBlend.Background = left;

        var right = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0.5), EndPoint = new Windows.Foundation.Point(1, 0.5) };
        right.GradientStops.Add(new GradientStop { Color = HeroTintClear, Offset = 0 });
        right.GradientStops.Add(new GradientStop { Color = HeroTintColor, Offset = 1 });
        HeroRightBlend.Background = right;
    }

    private void StartGreetingTimer()
    {
        if (_greetingTimer is null)
        {
            _greetingTimer = DispatcherQueue.CreateTimer();
            _greetingTimer.Interval = TimeSpan.FromSeconds(30);
            _greetingTimer.IsRepeating = true;
            _greetingTimer.Tick += (_, _) =>
            {
                if (_pageActive) RefreshGreeting();
            };
        }
        _greetingTimer.Start();
    }

    /// <summary>按本地时间刷新问候语（跨时段由 30 秒定时器接住）。</summary>
    private void RefreshGreeting()
    {
        var hour = DateTime.Now.Hour;
        var greet = hour switch
        {
            >= 5 and < 11 => "早上好",
            >= 11 and < 13 => "中午好",
            >= 13 and < 18 => "下午好",
            _ => "晚上好",
        };

        var name = CurrentAccountDisplayName();
        var text = name.Length > 0 ? $"{greet}，欢迎回来，{name}" : $"{greet}，欢迎回来";
        if (!string.Equals(GreetingText.Text, text, StringComparison.Ordinal))
            GreetingText.Text = text;
    }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetUserNameExW(int nameFormat, StringBuilder? buffer, ref uint size);

    /// <summary>Windows 当前账户显示名；取不到回退用户名，再取不到返回空串（用无名字文案）。</summary>
    private static string CurrentAccountDisplayName()
    {
        try
        {
            const int nameDisplay = 3;
            uint size = 0;
            GetUserNameExW(nameDisplay, null, ref size);
            if (size > 1)
            {
                var sb = new StringBuilder((int)size);
                if (GetUserNameExW(nameDisplay, sb, ref size))
                {
                    var value = sb.ToString().Trim();
                    if (value.Length > 0) return value;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("home", "Pages/WelcomePageV2.xaml.cs:CurrentAccountDisplayName", ex);
        }

        try { return (Environment.UserName ?? "").Trim(); }
        catch { return ""; /* 取不到用户名时用无名字问候 */ }
    }

    // ── 公告 ────────────────────────────────────────────────

    private async Task LoadNoticesAsync()
    {
        try
        {
            await Task.Delay(1200);
            if (!_pageActive) return;
            var items = await NoticeFeed.LoadAsync(ShellConfig.ShellVersion);
            if (!_pageActive) return;
            RenderNotices(items);
        }
        catch (Exception ex)
        {
            AppLog.Warn("notice", "分发展示失败：" + ex.GetType().Name + " " + ex.Message);
        }
    }

    private void RenderNotices(IReadOnlyList<NoticeItem> items)
    {
        NoticeHost.Children.Clear();
        foreach (var item in items)
            NoticeHost.Children.Add(BuildNoticeBar(item));
        // 没有公告时整块收起，避免占位（公告区位于 Hero 图片下方）
        NoticeHost.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static InfoBar BuildNoticeBar(NoticeItem item) => new()
    {
        IsOpen = true,
        IsClosable = false,
        Severity = item.Level switch
        {
            "success" => InfoBarSeverity.Success,
            "warning" => InfoBarSeverity.Warning,
            "error" => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational,
        },
        Title = item.Title,
        Message = item.Body,
        ActionButton = BuildNoticeAction(item),
    };

    private static HyperlinkButton? BuildNoticeAction(NoticeItem item)
    {
        if (item.Link.Length == 0) return null;
        if (!Uri.TryCreate(item.Link, UriKind.Absolute, out var uri)) return null;

        return new HyperlinkButton
        {
            Content = item.LinkText.Length > 0 ? item.LinkText : "查看详情",
            NavigateUri = uri,
        };
    }

    // ── 快速开始入口（WinUI Gallery 式大卡片，2 列宽裕排布） ────

    private void BuildQuickEntries()
    {
        var cols = _quickCols == 1 ? 1 : 2;

        QuickEntryGrid.Children.Clear();
        QuickEntryGrid.RowDefinitions.Clear();
        QuickEntryGrid.ColumnDefinitions.Clear();
        for (var c = 0; c < cols; c++)
            QuickEntryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < EntryDefs.Length; i++)
        {
            if (i % cols == 0)
                QuickEntryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var button = BuildEntryButton(EntryDefs[i]);
            Grid.SetRow(button, i / cols);
            Grid.SetColumn(button, i % cols);
            // 入口数为奇数时末项横跨两列，避免最后一行左侧孤零零一张卡、右边空一片（2026-12-20 反馈稀疏）
            if (cols == 2 && i == EntryDefs.Length - 1 && EntryDefs.Length % 2 == 1)
                Grid.SetColumnSpan(button, 2);
            QuickEntryGrid.Children.Add(button);
        }
    }

    private Button BuildEntryButton((string Tag, string Title, string Subtitle, string Glyph) def)
    {
        // 图标左上、标题与说明左下、指引箭头右下（图吧工具箱 / WinUI Gallery 大卡片排法）
        var icon = new FontIcon
        {
            Glyph = def.Glyph,
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };

        var title = new TextBlock
        {
            Text = def.Title,
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };
        var subtitle = new TextBlock
        {
            Text = def.Subtitle,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = ThemeBrush.Get(this, "TextFillColorSecondaryBrush"),
        };
        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        textStack.Children.Add(title);
        textStack.Children.Add(subtitle);

        var arrow = new FontIcon
        {
            Glyph = "\uE72A",
            FontSize = 12,
            Opacity = 0.55,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 2),
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };

        var bottom = new Grid { ColumnSpacing = 10 };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.Children.Add(textStack);
        Grid.SetColumn(arrow, 1);
        bottom.Children.Add(arrow);

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.Children.Add(icon);
        Grid.SetRow(bottom, 2);
        content.Children.Add(bottom);

        var button = new Button
        {
            Tag = def.Tag,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(16, 12, 16, 12),
            MinHeight = 92,
            CornerRadius = new CornerRadius(8),
            Background = ThemeBrush.Get(this, "CardBackgroundFillColorDefaultBrush"),
            BorderBrush = ThemeBrush.Get(this, "CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
        };
        button.Click += Entry_Click;
        // 按钮内容是拼出来的面板，自动化名不会自动从里面取，必须显式给（键盘 / 读屏可达）
        AutomationProperties.SetName(button, def.Title);
        return button;
    }

    private void Entry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;

        switch (tag)
        {
            case "tools-classroom":
                App.MainWindow?.Shell.NavigateToClassroomTools();
                break;
            case "tools-system":
                App.MainWindow?.Shell.NavigateToSystemTools();
                break;
            case "tools-utility":
                App.MainWindow?.Shell.NavigateToUtilityTools();
                break;
            case "submit":
                ClassSoftwareHub.Desktop.Views.Submit.SubmitWizardWindow.Show();
                break;
            default:
                App.MainWindow?.Shell.NavigateTo(tag);
                break;
        }
    }

    // ── 推荐页面（Win11「推荐设置」式卡片：图标 + 标题/说明 + chevron，行间细分隔线） ──

    /// <summary>
    /// 每次进入主页从页面池随机抽 5 项：固定的 5 个分区页 + 工具清单里所有实际页面（不含窗口型 / 隐藏项）。
    /// 使用 Random.Shared 洗牌，抽中结果在本次会话内保持稳定（主题切换不重抽）。
    /// </summary>
    private void PickMoreEntries()
    {
        var pool = new List<(string Tag, string Title, string Subtitle, string Glyph)>(MoreEntryPoolBase);
        var seen = new HashSet<string>(MoreEntryPoolBase.Select(x => x.Tag), StringComparer.Ordinal);

        foreach (var tool in ToolCatalog.All)
        {
            if (tool.Page is null || tool.WindowType is not null || !ToolCatalog.IsAvailable(tool)) continue;
            if (!seen.Add(tool.Id)) continue;

            var desc = tool.Desc;
            var lineEnd = desc.IndexOf('\n');
            if (lineEnd > 0) desc = desc[..lineEnd].Trim();
            pool.Add((tool.Id, tool.Name, desc, string.IsNullOrEmpty(tool.Glyph) ? "\uE8A5" : tool.Glyph));
        }

        _morePicks = pool.OrderBy(_ => Random.Shared.Next()).Take(5).ToList();
    }

    private void BuildMoreEntries()
    {
        MoreEntriesList.Children.Clear();
        MoreEntriesList.RowDefinitions.Clear();
        if (_morePicks.Count == 0) PickMoreEntries();

        // 行高按星号均分卡片剩余高度（卡片撑满左栏余量，与右栏底部齐平且不留大空隙）
        for (var i = 0; i < _morePicks.Count; i++)
        {
            if (i > 0)
            {
                MoreEntriesList.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var divider = new Border
                {
                    Height = 1,
                    Margin = new Thickness(12, 0, 12, 0),
                    Background = ThemeBrush.Get(this, "DividerStrokeColorDefaultBrush"),
                };
                Grid.SetRow(divider, MoreEntriesList.RowDefinitions.Count - 1);
                MoreEntriesList.Children.Add(divider);
            }

            MoreEntriesList.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var row = BuildMoreEntryRow(_morePicks[i]);
            Grid.SetRow(row, MoreEntriesList.RowDefinitions.Count - 1);
            MoreEntriesList.Children.Add(row);
        }
    }

    private Button BuildMoreEntryRow((string Tag, string Title, string Subtitle, string Glyph) def)
    {
        var primary = ThemeBrush.Get(this, "TextFillColorPrimaryBrush");
        var secondary = ThemeBrush.Get(this, "TextFillColorSecondaryBrush");

        var icon = new FontIcon
        {
            Glyph = def.Glyph,
            FontSize = 18,
            Width = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = primary,
        };

        var title = new TextBlock
        {
            Text = def.Title,
            FontSize = 14.5,
            Foreground = primary,
        };
        var subtitle = new TextBlock
        {
            Text = def.Subtitle,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = secondary,
        };
        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(title);
        textStack.Children.Add(subtitle);

        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = primary,
        };

        var content = new Grid { ColumnSpacing = 10 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(icon);
        Grid.SetColumn(textStack, 1);
        content.Children.Add(textStack);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(chevron);

        var button = new Button
        {
            Tag = def.Tag,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(12, 9, 12, 9),
            MinHeight = 58,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
        };
        button.Click += Entry_Click;
        AutomationProperties.SetName(button, def.Title);
        return button;
    }

    // ── 五个常用链接 ──────────────────────────────────────────

    private void BuildQuickLinks()
    {
        LinksGrid.Children.Clear();
        LinksGrid.ColumnDefinitions.Clear();

        var links = QuickLinks.Build(App.Content.Ui);
        var color = ((SolidColorBrush)ThemeBrush.Get(this, "TextFillColorPrimaryBrush")).Color;
        var primary = ThemeBrush.Get(this, "TextFillColorPrimaryBrush");

        for (var i = 0; i < links.Count; i++)
            LinksGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < links.Count; i++)
        {
            var link = links[i];
            var body = new StackPanel { Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            var image = string.IsNullOrEmpty(link.IconSvg) ? null : QuickLinkIconLoader.GetIcon(link.IconSvg, color);
            if (image is not null)
            {
                body.Children.Add(new Image
                {
                    Source = image,
                    Width = 22,
                    Height = 22,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }
            else
            {
                body.Children.Add(new FontIcon
                {
                    Glyph = link.Glyph,
                    FontSize = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = primary,
                });
            }

            body.Children.Add(new TextBlock
            {
                Text = link.Name,
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = primary,
            });

            var button = new Button
            {
                Tag = link,
                Content = body,
                Padding = new Thickness(4, 8, 4, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                BorderThickness = new Thickness(0),
            };
            button.Click += QuickLink_Click;
            AutomationProperties.SetName(button, link.Name);
            Grid.SetColumn(button, i);
            LinksGrid.Children.Add(button);
        }
    }

    private void QuickLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: QuickLink link }) return;

        if (link.Dialog == "sponsor")
        {
            _ = Views.SponsorDialog.ShowForAsync(this);
            return;
        }

        if (link.Tag.Length > 0)
        {
            App.MainWindow?.Shell.NavigateTo(link.Tag);
            return;
        }
        if (link.Url.Length > 0)
            App.MainWindow?.OpenExternal(link.Url);
    }

    // ── 推荐应用：一次 8 个成列表，定时逐行交错轮换 ─────────────

    private void BuildRecommendations()
    {
        var apps = App.Content.Apps;
        _recommendQueue = apps.Count == 0
            ? new List<SoftwareApp>()
            : apps.OrderBy(a => StableRank.Of(a.Id + "#" + _recommendSeed)).ToList();

        _recommendCursor = 0;
        StopStagger();
        RenderRecommendRows(WindowPicks(_recommendCursor));
        UpdateRecommendTimer();
    }

    /// <summary>从排好序的全量清单里取从 <paramref name="cursor"/> 起的 8 个（越界回绕）。</summary>
    private List<SoftwareApp> WindowPicks(int cursor)
    {
        var total = _recommendQueue.Count;
        if (total == 0) return new List<SoftwareApp>();

        var take = Math.Min(RecommendCount, total);
        var list = new List<SoftwareApp>(take);
        for (var i = 0; i < take; i++)
            list.Add(_recommendQueue[(cursor + i) % total]);
        return list;
    }

    private void ClearRecommendRows()
    {
        foreach (var row in _recommendRows)
        {
            if (row.App is not null) row.App.PropertyChanged -= OnRecommendAppPropertyChanged;
            row.App = null;
        }
        _recommendRows.Clear();
        RecommendList.Children.Clear();
    }

    private void RenderRecommendRows(List<SoftwareApp> picks)
    {
        if (!_pageActive) return;

        ClearRecommendRows();
        _recommendPicks = new List<SoftwareApp>(picks);

        if (picks.Count == 0)
        {
            RecommendEmpty.Visibility = Visibility.Visible;
            RerollButton.IsEnabled = false;
            return;
        }

        RecommendEmpty.Visibility = Visibility.Collapsed;
        RerollButton.IsEnabled = true;

        foreach (var app in picks)
        {
            var row = CreateRecommendRow();
            ApplyRowContent(row, app);
            _recommendRows.Add(row);
            RecommendList.Children.Add(row.Button);
        }
    }

    private RecommendRow CreateRecommendRow()
    {
        var iconImage = new Image
        {
            Width = 40,
            Height = 40,
            Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed,
        };

        var letterText = new TextBlock
        {
            FontSize = 17,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };
        var letterTile = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Background = ThemeBrush.Get(this, "ControlFillColorSecondaryBrush"),
            Child = letterText,
            Visibility = Visibility.Collapsed,
        };

        var iconHost = new Grid
        {
            Width = 40,
            Height = 40,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // 应用图标加圆角（8）：Border 圆角裁切图标矩形四角，方形小图标不再显硬边（2026-12-20 反馈）
        var iconFrame = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(1, 0, 0, 0)),
            Child = iconImage,
        };
        iconHost.Children.Add(letterTile);
        iconHost.Children.Add(iconFrame);

        var nameText = new TextBlock
        {
            FontSize = 14.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };
        var metaText = new TextBlock
        {
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = ThemeBrush.Get(this, "TextFillColorSecondaryBrush"),
        };
        var textStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        textStack.Children.Add(nameText);
        textStack.Children.Add(metaText);

        var chevron = new FontIcon
        {
            Glyph = "\uE76C",
            FontSize = 12,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        };

        var content = new Grid { ColumnSpacing = 12 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(iconHost);
        Grid.SetColumn(textStack, 1);
        content.Children.Add(textStack);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(chevron);

        var slide = new TranslateTransform();
        content.RenderTransform = slide;

        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(12, 10, 14, 10),
            MinHeight = 70,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
        };
        button.Click += RecommendRow_Click;

        return new RecommendRow
        {
            Button = button,
            Content = content,
            IconImage = iconImage,
            LetterTile = letterTile,
            LetterText = letterText,
            NameText = nameText,
            MetaText = metaText,
            Slide = slide,
        };
    }

    private static ImageSource? ResolveRowIcon(SoftwareApp app)
        => ContentIcons.GetFreshLocalIcon(app.Icon, 80) ?? app.IconImage;

    private void ApplyRowContent(RecommendRow row, SoftwareApp app)
    {
        if (row.App is not null) row.App.PropertyChanged -= OnRecommendAppPropertyChanged;
        row.App = app;
        app.PropertyChanged += OnRecommendAppPropertyChanged;

        row.Button.Tag = app;
        row.NameText.Text = app.Name;

        var meta = app.MetaText;
        row.MetaText.Text = meta;
        row.MetaText.Visibility = string.IsNullOrWhiteSpace(meta) ? Visibility.Collapsed : Visibility.Visible;

        var source = ResolveRowIcon(app);
        if (source is not null)
        {
            row.IconImage.Source = source;
            row.IconImage.Visibility = Visibility.Visible;
            row.LetterTile.Visibility = Visibility.Collapsed;
        }
        else
        {
            row.IconImage.Source = null;
            row.IconImage.Visibility = Visibility.Collapsed;
            row.LetterText.Text = FirstChar(app.Name);
            row.LetterTile.Visibility = Visibility.Visible;
        }

        AutomationProperties.SetName(row.Button, app.Name);
    }

    private void OnRecommendAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SoftwareApp.IconImage) or nameof(SoftwareApp.IconPlaceholder))) return;
        if (sender is not SoftwareApp app) return;

        void Apply()
        {
            if (!_pageActive) return;
            var row = _recommendRows.FirstOrDefault(r => ReferenceEquals(r.App, app));
            if (row is null) return;

            var source = ResolveRowIcon(app);
            if (source is null) return;
            row.IconImage.Source = source;
            row.IconImage.Visibility = Visibility.Visible;
            row.LetterTile.Visibility = Visibility.Collapsed;
        }

        if (DispatcherQueue.HasThreadAccess) Apply();
        else DispatcherQueue.TryEnqueue(Apply);
    }

    private void RecommendRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SoftwareApp app }) return;
        Frame.Navigate(typeof(DetailPage), app.Id, NavTransitions.Enter(Frame, typeof(DetailPage)));
    }

    private void Reroll_Click(object sender, RoutedEventArgs e)
    {
        if (_recommendBusy) return;

        _recommendSeed = Random.Shared.Next();
        var apps = App.Content.Apps;
        _recommendQueue = apps.Count == 0
            ? new List<SoftwareApp>()
            : apps.OrderBy(a => StableRank.Of(a.Id + "#" + _recommendSeed)).ToList();
        _recommendCursor = 0;

        var picks = WindowPicks(0);
        if (picks.Count == 0)
        {
            RenderRecommendRows(picks);
        }
        else
        {
            // 手动「换一批」与定时轮换走同一套逐行错位动画
            PlayPicksStaggered(picks);
        }
        UpdateRecommendTimer();
    }

    private void UpdateRecommendTimer()
    {
        var shouldRun = _pageActive
            && !_recommendPointerOver
            && !_recommendFocused
            && _recommendQueue.Count > RecommendCount;

        if (!shouldRun)
        {
            _recommendTimer?.Stop();
            return;
        }

        if (_recommendTimer is null)
        {
            _recommendTimer = DispatcherQueue.CreateTimer();
            _recommendTimer.Interval = TimeSpan.FromSeconds(RecommendIntervalSeconds);
            _recommendTimer.IsRepeating = true;
            _recommendTimer.Tick += (_, _) => RotateRecommendations();
        }
        // 恢复时重新计时，避免暂停后一松开就立刻换
        _recommendTimer.Stop();
        _recommendTimer.Start();
    }

    /// <summary>
    /// 换一批 8 个：行数与当前一致且允许动画时逐行错开（65ms）替换并淡入归位；
    /// 否则（首次、减少动画）直接整批渲染。自动轮换与手动「换一批」共用。
    /// </summary>
    private void PlayPicksStaggered(List<SoftwareApp> picks)
    {
        _recommendPicks = new List<SoftwareApp>(picks);

        if (picks.Count == 0 || _recommendRows.Count != picks.Count)
        {
            RenderRecommendRows(picks);
            return;
        }

        if (!AnimationsEnabled())
        {
            for (var i = 0; i < _recommendRows.Count; i++)
                ApplyRowContent(_recommendRows[i], picks[i % picks.Count]);
            return;
        }

        _recommendBusy = true;
        _staggerIndex = 0;

        if (_staggerTimer is null)
        {
            _staggerTimer = DispatcherQueue.CreateTimer();
            _staggerTimer.Interval = TimeSpan.FromMilliseconds(RecommendStaggerMs);
            _staggerTimer.IsRepeating = true;
            _staggerTimer.Tick += (_, _) => OnStaggerTick();
        }
        _staggerTimer.Stop();
        _staggerTimer.Start();
    }

    /// <summary>到点换下一批 8 个：逐行错开（每行间隔 65ms）替换，系统「减少动画」时直接全换。</summary>
    private void RotateRecommendations()
    {
        if (!_pageActive || _recommendBusy || _recommendQueue.Count <= RecommendCount || _recommendRows.Count == 0)
            return;

        _recommendCursor = (_recommendCursor + RecommendCount) % _recommendQueue.Count;
        var picks = WindowPicks(_recommendCursor);
        if (picks.Count == 0) return;

        PlayPicksStaggered(picks);
    }

    private void OnStaggerTick()
    {
        if (!_pageActive || _staggerIndex >= _recommendRows.Count || _recommendPicks.Count == 0)
        {
            StopStagger();
            return;
        }

        var row = _recommendRows[_staggerIndex];
        var app = _recommendPicks[_staggerIndex % _recommendPicks.Count];
        _staggerIndex++;

        ApplyRowContent(row, app);
        PlayRowReveal(row);

        if (_staggerIndex >= _recommendRows.Count) StopStagger();
    }

    private void StopStagger()
    {
        _staggerTimer?.Stop();
        _staggerIndex = 0;
        _recommendBusy = false;
    }

    /// <summary>单行换内容后轻微淡入 + 右移归位，体感是「一行接一行错开换」。</summary>
    private static void PlayRowReveal(RecommendRow row)
    {
        row.Content.Opacity = 0.2;
        row.Slide.X = 10;

        var fade = new DoubleAnimation
        {
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
        };
        Storyboard.SetTarget(fade, row.Content);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var slide = new DoubleAnimation
        {
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(slide, row.Slide);
        Storyboard.SetTargetProperty(slide, "X");

        var board = new Storyboard();
        board.Children.Add(fade);
        board.Children.Add(slide);
        board.Begin();
    }

    private static bool AnimationsEnabled()
    {
        try { return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; }
        catch { return true; /* 读不到系统设置时按默认可动画处理 */ }
    }

    private void RecommendCard_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _recommendPointerOver = true;
        UpdateRecommendTimer();
    }

    private void RecommendCard_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _recommendPointerOver = false;
        UpdateRecommendTimer();
    }

    private void RecommendCard_GotFocus(object sender, RoutedEventArgs e)
    {
        _recommendFocused = true;
        UpdateRecommendTimer();
    }

    private void RecommendCard_LostFocus(object sender, RoutedEventArgs e)
    {
        _recommendFocused = false;
        UpdateRecommendTimer();
    }

    private static string FirstChar(string name)
    {
        var t = name?.Trim() ?? "";
        return t.Length == 0 ? "?" : t[..1].ToUpperInvariant();
    }

    // ── 更新状态项（Win11 设置 / PowerToys 同款状态块，整项可点；只有点它才联网） ──

    private static string ChannelText()
        => UpdateChannels.ToDisplay(UpdateChannels.Parse(App.Settings.Current.UpdateChannel));

    private bool TryGetPendingInstall(out string tag)
    {
        tag = "";
        var s = App.Settings.Current;
        var path = s.UpdatePendingPath ?? "";
        if (path.Length == 0) return false;

        if (!System.IO.File.Exists(path)
            || s.UpdatePendingTag == ShellConfig.VersionPrefix + ShellConfig.ShellVersion)
        {
            s.UpdatePendingPath = "";
            s.UpdatePendingTag = "";
            App.Settings.Save();
            return false;
        }

        tag = s.UpdatePendingTag.Length > 0 ? s.UpdatePendingTag : "新版本";
        return true;
    }

    private void SetUpdateStatus(string glyph, bool busy, string title, string subtitle, string? toolTip)
    {
        UpdateStatusIcon.Glyph = glyph;
        UpdateStatusIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        UpdateStatusRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateStatusRing.IsActive = busy;
        UpdateStatusTitle.Text = title;
        UpdateStatusSubtitle.Text = subtitle;
        ToolTipService.SetToolTip(UpdateStatusButton, toolTip);
    }

    private void RefreshUpdateUi()
    {
        if (!_pageActive) return;

        if (_checkingUpdate)
        {
            SetUpdateStatus("\uE895", true, "正在检查更新…", "正在连接更新服务", null);
            return;
        }

        if (_updating)
        {
            var installing = _updatingInstalling;
            var tag = _activeRelease?.Tag ?? "新版本";
            if (installing)
                SetUpdateStatus("\uE895", true, $"正在安装 {tag}…", "完成后应用将自动重新打开", null);
            else
                SetUpdateStatus("\uE895", true, $"正在下载 {tag}…", "可在更新窗口查看进度或取消", null);
            return;
        }

        if (TryGetPendingInstall(out var pendingTag))
        {
            SetUpdateStatus("\uE896", false, "更新已就绪", $"{pendingTag} · 点击立即安装", "立即安装");
            return;
        }

        if (_updateFailed)
        {
            SetUpdateStatus("\uE783", false, "更新失败", "点击重试下载并安装", "重试");
            return;
        }

        if (UpdateNotice.Pending is { } found)
        {
            SetUpdateStatus("\uE896", false, $"发现新版本 {found.Tag}", "点击立即下载并安装", "立即更新");
            return;
        }

        if (_checkFailed)
        {
            SetUpdateStatus("\uE783", false, "检查更新失败", "点击重试", "重试");
            return;
        }

        if (_lastCheckFoundUpdate == false)
        {
            SetUpdateStatus("\uE930", false, "已是最新版本", "点击可再次检查", "检查更新");
            return;
        }

        // 初始态（本次启动还没点过检查）
        SetUpdateStatus("\uE895", false, "尚未检查更新", "点击检查更新", "检查更新");
    }

    private async void UpdateAction_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate || _updating || !_pageActive) return;

        if (TryGetPendingInstall(out _))
        {
            await InstallPendingAsync();
            return;
        }

        if (_updateFailed)
        {
            _updateFailed = false;
            if (_failedRelease is { } failed)
            {
                await StartUpdateAsync(failed);
                return;
            }
            await CheckForUpdatesAsync();
            return;
        }

        if (_checkFailed)
        {
            _checkFailed = false;
            await CheckForUpdatesAsync();
            return;
        }

        if (UpdateNotice.Pending is { } found)
        {
            await StartUpdateAsync(found);
            return;
        }

        await CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        _checkingUpdate = true;
        _checkFailed = false;
        RefreshUpdateUi();

        try
        {
            var service = UpdateService.CreateDefault();
            if (!service.Source.IsConfigured)
            {
                AppLog.Warn("update", "主页检查更新被跳过：更新源未配置");
                _checkFailed = true;
                return;
            }

            var channel = UpdateChannels.Parse(App.Settings.Current.UpdateChannel);
            var result = await service.CheckAsync(channel, ShellConfig.ShellVersion);
            if (result is { HasUpdate: true, Release: { } found })
            {
                UpdateNotice.Set(found);
                _failedRelease = found;
                _lastCheckFoundUpdate = true;
                _updateFailed = false;
            }
            else
            {
                UpdateNotice.Clear();
                _lastCheckFoundUpdate = false;
                _updateFailed = false;
                _failedRelease = null;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("update", "主页检查更新失败：" + ex.Message);
            _checkFailed = true;
        }
        finally
        {
            _checkingUpdate = false;
            RefreshUpdateUi();
        }
    }

    private async Task StartUpdateAsync(UpdateRelease release)
    {
        if (_updating || XamlRoot is not { } root) return;

        _updating = true;
        _updatingInstalling = false;
        _updateFailed = false;
        _flowFailed = false;
        _activeRelease = release;
        RefreshUpdateUi();

        void OnStage(UpdateFlow.UpdateFlowStage stage)
        {
            if (stage == UpdateFlow.UpdateFlowStage.Installing)
            {
                _updatingInstalling = true;
                if (DispatcherQueue.HasThreadAccess) RefreshUpdateUi();
                else DispatcherQueue.TryEnqueue(RefreshUpdateUi);
            }
            else if (stage == UpdateFlow.UpdateFlowStage.Failed)
            {
                _flowFailed = true;
            }
        }

        try
        {
            var service = UpdateService.CreateDefault();
            var ok = await UpdateFlow.RunAsync(root, service, release, "正在更新", OnStage);
            if (!ok && _flowFailed)
            {
                _updateFailed = true;
                _failedRelease = release;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("update", "主页更新流程异常：" + ex.Message);
            _updateFailed = true;
            _failedRelease = release;
        }
        finally
        {
            _updating = false;
            _updatingInstalling = false;
            _activeRelease = null;
            RefreshUpdateUi();
        }
    }

    private async Task InstallPendingAsync()
    {
        if (_updating) return;

        _updating = true;
        _updatingInstalling = true;
        _updateFailed = false;
        _activeRelease = null;
        RefreshUpdateUi();

        try
        {
            await UpdateFlow.InstallPendingNowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("update", "主页安装待装更新失败：" + ex.Message);
            _updateFailed = true;
        }
        finally
        {
            _updating = false;
            _updatingInstalling = false;
            RefreshUpdateUi();
        }
    }

    private void OpenOfficialSite_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenExternal(OfficialSiteUrl);

    private void OpenWeb_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenExternal(WebAppUrl);

    // ── 系统信息（底部通栏，异步读取不挡首屏） ─────────────────

    private async Task LoadSystemInfoAsync()
    {
        SystemStateText.Text = "正在读取系统信息…";
        SystemStateText.Visibility = Visibility.Visible;

        try
        {
            var info = await Task.Run(SystemInfo.Gather);
            _hardwareLines = info.Hardware;
            _systemLines = info.System;
            if (!_pageActive) return;

            FillCompactRows(HardwareList, info.Hardware);
            FillCompactRows(SystemList, info.System);
            SystemStateText.Text = "";
            SystemStateText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            AppLog.Warn("home", "读取系统信息失败：" + ex.Message);
            if (!_pageActive) return;
            SystemStateText.Text = "暂时无法读取系统信息。";
            SystemStateText.Visibility = Visibility.Visible;
        }
    }

    private void RefreshSystemInfoColors()
    {
        if (_hardwareLines is not null) FillCompactRows(HardwareList, _hardwareLines);
        if (_systemLines is not null) FillCompactRows(SystemList, _systemLines);
    }

    private void FillCompactRows(StackPanel panel, IReadOnlyList<SystemInfo.InfoLine> lines)
    {
        panel.Children.Clear();
        var primary = ThemeBrush.Get(this, "TextFillColorPrimaryBrush");
        var secondary = ThemeBrush.Get(this, "TextFillColorSecondaryBrush");

        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0 && Resources["InfoRowDivider"] is Style divider)
                panel.Children.Add(new Border { Style = divider });

            var line = lines[i];
            // 字号放大（标签 13 / 值 14）并放宽行高，长值换行不再挤成一团（2026-12-20 反馈可读性差）
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 10, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock
            {
                Text = line.Label,
                FontSize = 13,
                Foreground = secondary,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0),
            };
            var value = new TextBlock
            {
                Text = line.Value,
                FontSize = 14.5,
                LineHeight = 23,
                TextWrapping = TextWrapping.WrapWholeWords,
                Foreground = primary,
                VerticalAlignment = VerticalAlignment.Top,
                IsTextSelectionEnabled = true,
            };
            ToolTipService.SetToolTip(value, line.Value);

            Grid.SetColumn(value, 1);
            row.Children.Add(label);
            row.Children.Add(value);
            panel.Children.Add(row);
        }
    }
}
