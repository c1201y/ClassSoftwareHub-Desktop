using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Text;
using Windows.System;
using Windows.Storage.Pickers;

namespace ClassSoftwareHub.Desktop.Pages;










public sealed partial class ShellPage : UserControl
{
    
    public TitleBar TitleBarElement => AppTitleBar;

    public ShellPage()
    {
        InitializeComponent();

        
        

        InitSearch();

        
        
        ApplyNavLayout();

        
        BuildExperimentalNavItems();

        
        
        

        
        
        

        
        Services.DownloadManager.Current.Changed += UpdateDownloadBadge;
        UpdateDownloadBadge();

        

        
        
        
        
        ContentFrame.Navigating += (_, e) => PerfLog.NavBegin(CurrentTag);
        ContentFrame.Navigated += (_, e) =>
        {
            PerfLog.NavEnd(ContentFrame.Content);
            UpdateBackButton();
            SyncSelectionFromFrame(e);
            Services.MemoryTrimmer.ScheduleAfterNavigate();
        };

        // 原生 TitleBar 的标题走的是 Caption 字重；应用名一直是加粗的（2026-11-28 补回）。
        // 模板里那个 TextBlock 不对外的名字，按文本找出来设字重，⛔ 不去碰控件模板。
        AppTitleBar.Loaded += (_, _) =>
            DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RestoreBoldTitle);
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    private void ApplyNavLayout()
    {
        var managed = new HashSet<string>(
            NavLayout.All.Select(p => p.Tag), StringComparer.OrdinalIgnoreCase);

        
        for (var i = Nav.MenuItems.Count - 1; i >= 0; i--)
        {
            if (Nav.MenuItems[i] is NavigationViewItem { Tag: string tag } && managed.Contains(tag))
                Nav.MenuItems.RemoveAt(i);
        }

        
        ClassroomToolsNav.MenuItems.Clear();
        UtilityToolsNav.MenuItems.Clear();
        SystemToolsNav.MenuItems.Clear();

        
        var top = NavLayout.All
            .Where(p => p.AboveFunctionPlot == false && NavLayout.IsTopLevel(p.Tag))
            .OrderBy(p => p.Group switch { ToolGroup.System => 2, ToolGroup.Utility => 1, _ => 0 })
            .ToList();

        var at = Nav.MenuItems.IndexOf(ClassroomToolsNav);
        foreach (var placeable in top)
            Nav.MenuItems.Insert(at++, NavigationItemFor(placeable));

        
        foreach (var placeable in NavLayout.Pages.Where(p => p.AboveFunctionPlot))
        {
            if (!NavLayout.IsTopLevel(placeable.Tag)) continue;
            var aboveAt = Nav.MenuItems.IndexOf(DocsNav);
            if (aboveAt < 0) aboveAt = Nav.MenuItems.IndexOf(ClassroomToolsNav);
            if (aboveAt >= 0) Nav.MenuItems.Insert(aboveAt, NavigationItemFor(placeable));
        }

        
        foreach (var group in new[] { ToolGroup.Classroom, ToolGroup.Utility, ToolGroup.System })
        {
            var parent = group switch
            {
                ToolGroup.System => SystemToolsNav,
                ToolGroup.Utility => UtilityToolsNav,
                _ => ClassroomToolsNav,
            };
            foreach (var placeable in NavLayout.SecondLevel(group))
            {
                parent.MenuItems.Add(new NavigationViewItem
                {
                    Content = placeable.Name,
                    Tag = placeable.Tag,
                    Icon = new FontIcon { Glyph = placeable.Glyph },
                });
            }
        }

        
        SelectTag(CurrentTag);

        

        AppLog.Step("shell", $"导航布局：一级 {Nav.MenuItems.OfType<NavigationViewItem>().Count()} 项，"
            + $"课堂工具 {ClassroomToolsNav.MenuItems.Count} 项，实用工具 {UtilityToolsNav.MenuItems.Count} 项，系统工具 {SystemToolsNav.MenuItems.Count} 项");
    }

    
    
    
    private NavigationViewItem NavigationItemFor(NavPlaceable placeable)
    {
        NavigationViewItem? existing = placeable.Tag switch
        {
            "announce" => AnnounceNav,
            "dictionary" => DictionaryNav,
            "docs" => DocsNav,
            _ => null,
        };

        return existing ?? new NavigationViewItem
        {
            Content = placeable.Name,
            Tag = placeable.Tag,
            Icon = new FontIcon { Glyph = placeable.Glyph },
        };
    }

    
    
    
    public void ReloadNavLayout()
    {
        ApplyNavLayout();

        
        
        if (CurrentTag is "tools-classroom" or "tools-utility" or "tools-system") NavigateTo(CurrentTag);
    }

    
    
    
    
    
    
    
    
    
    
    
    private void BuildExperimentalNavItems()
    {
        // 2026-12-13：唯一一项「程序专杀」已转正（2026-12-20 起与白板专杀/自动关机/幽灵文件清理/编码哈希工具同归实用工具），catalog 为空。
        // 分组没有子项就整块收起，不留一个点进去空空如也的壳（页与路由都保留，深链仍可进）。
        if (ExperimentalFeatureCatalog.All.Count == 0)
        {
            ExperimentalNav.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var def in ExperimentalFeatureCatalog.All)
        {
            ExperimentalNav.MenuItems.Add(new NavigationViewItem
            {
                Content = def.Name,
                Tag = def.Tag,
                Icon = new FontIcon { Glyph = def.Glyph },
            });
        }
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    

    
    
    
    
    
    
    
    

    

    
    
    
    
    
    
    
    

    
    
    
    
    

    

    
    
    
    
    
    
    
    
    
    
    

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    

    

    
    private void UpdateDownloadBadge()
    {
        try
        {
            var active = Services.DownloadManager.Current.ActiveCount;
            DownloadsBadge.Value = active;
            DownloadsBadge.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellPage", "Pages/ShellPage.xaml.cs:328", __ex); }
    }

    private void DownloadsButton_Click(object sender, RoutedEventArgs e) => NavigateTo("downloads");

    private void FeedbackButton_Click(object sender, RoutedEventArgs e) => NavigateTo("feedback");

    
    private void UpdateBackButton()
    {
        // 只在能后退时出现；首页/单次跳转后不该摆一颗点了没反应的灰箭头（2026-11-28）。
        AppTitleBar.IsBackButtonVisible = ContentFrame.CanGoBack;
    }

    /// <summary>
    /// Frame.GoBack() 只换页面，不会碰 NavigationView 的选中项 —— 以前点返回后，
    /// 左侧那条选中竖条还停在上一页，看着像没退回去（2026-11-28 修）。
    /// 每次导航结束都按当前页面反查 tag，重新选一次；新导航时与 NavigateTo 里的 SelectTag 幂等。
    /// </summary>
    private void SyncSelectionFromFrame(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        try
        {
            var tag = ResolvePageTag(ContentFrame.Content, e.Parameter);
            if (tag.Length == 0) return;
            CurrentTag = tag;
            SelectTag(tag);
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "同步导航选中态失败：" + ex.Message);
        }
    }

    private static string ResolvePageTag(object? content, object? parameter)
    {
        if (content is null) return "home";
        var type = content.GetType();

        if (type == typeof(ToolsPage))
        {
            return (parameter as string) switch
            {
                "utility" => "tools-utility",
                "system" => "tools-system",
                _ => "tools-classroom",
            };
        }

        if (FixedPageTags.TryGetValue(type, out var tag)) return tag;

        // 内置工具页：tag 就是工具 Id，从目录里按页面类型反查
        var def = ToolCatalog.All.FirstOrDefault(t => t.Page == type);
        return def?.Id ?? "home";
    }

    private static readonly Dictionary<Type, string> FixedPageTags = new()
    {
        [typeof(WelcomePage)] = "home",
        [typeof(WelcomePageV2)] = "home",
        [typeof(SoftwarePage)] = "apps",
        [typeof(DetailPage)] = "apps",
        [typeof(AboutPage)] = "about",
        [typeof(FeedbackPage)] = "about",
        [typeof(FeedbackFormPage)] = "about",
        [typeof(ChangelogPage)] = "about",
        [typeof(DownloadsPage)] = "downloads",
        [typeof(MachineCheckPage)] = "machinecheck",
        [typeof(ProcessGuardPage)] = "procguard",
        [typeof(UninstallPage)] = "uninstaller",
        [typeof(StartupPage)] = "startup",
        [typeof(LogViewerPage)] = "logs",
        [typeof(DictionaryPage)] = "dictionary",
        [typeof(ExperimentalPage)] = "experimental",
        [typeof(SettingsPage)] = "settings",
        [typeof(SidebarLayoutPage)] = "sidebar",
        [typeof(SidebarLibraryPage)] = "sidebar-library",
        [typeof(SidebarAppsPage)] = "sidebar-apps",
        [typeof(SidebarLookPage)] = "sidebar-look",
        [typeof(SidebarToolsPage)] = "sidebar-tools",
        [typeof(Tools.AnnouncePage)] = "announce",
        [typeof(SubmitPage)] = "submit",
        [typeof(DocLibraryPage)] = "docs",
        [typeof(DocArticlePage)] = "docs",
        [typeof(HubAiPage)] = "hubai",
        [typeof(HubAiSettingsPage)] = "hubai-settings",
        [typeof(ToolHostPage)] = "tools",
    };

    /// <summary>标题栏里显示应用名的那个 TextBlock（原生控件模板内部元素）。</summary>
    private void RestoreBoldTitle()
    {
        var title = AppTitleBar.Title;
        if (string.IsNullOrEmpty(title)) return;
        if (FindTitleBlock(AppTitleBar, title) is { } block2)
            block2.FontWeight = FontWeights.Bold;
    }

    private static TextBlock? FindTitleBlock(DependencyObject root, string title)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && string.Equals(tb.Text, title, StringComparison.Ordinal))
                return tb;
            if (FindTitleBlock(child, title) is { } deep) return deep;
        }
        return null;
    }

    /// <summary>
    /// 展开 / 收起导航。宽屏（Expanded）时导航栏是常驻展开的，IsPaneOpen 在那里不起作用，
    /// 所以先把它切成图标条（LeftCompact）再谈展开收起；窄屏照原生行为开关。
    /// </summary>
    private void AppTitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        if (Nav.DisplayMode == NavigationViewDisplayMode.Expanded)
        {
            Nav.PaneDisplayMode = NavigationViewPaneDisplayMode.LeftCompact;
            Nav.IsPaneOpen = false;
            return;
        }

        if (Nav.PaneDisplayMode == NavigationViewPaneDisplayMode.LeftCompact && !Nav.IsPaneOpen)
        {
            Nav.PaneDisplayMode = NavigationViewPaneDisplayMode.Auto;
            Nav.IsPaneOpen = true;
            return;
        }

        Nav.IsPaneOpen = !Nav.IsPaneOpen;
    }

    private void AppTitleBar_BackRequested(TitleBar sender, object args)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack(ResolveBackTransition());
        UpdateBackButton();
    }

    // ══════════════════════════════════════════════════════
    //  页面过渡（表2-3，2026-12-13）
    // ══════════════════════════════════════════════════════

    /// <summary>
    /// 统一导航入口：所有页面跳转都从这里走，由 <see cref="NavTransitions"/> 挑过渡。
    /// ⛔ 只有这里可以碰 <c>ContentFrame.Navigate</c> —— 绕过去直接调就等于退回「全部淡入」。
    /// </summary>
    private void NavigateFrame(Type pageType, object? parameter = null)
    {
        ContentFrame.Navigate(pageType, parameter, NavTransitions.Enter(ContentFrame, pageType));
    }

    /// <summary>返回的过渡（退回浅层向左退出，同级淡入）。见 <see cref="NavTransitions.Back"/>。</summary>
    private NavigationTransitionInfo ResolveBackTransition()
        => NavTransitions.Back(ContentFrame);

    
    
    
    
    public static string CurrentTag { get; private set; } = "home";

    
    public void SetIcon(Microsoft.UI.Xaml.Media.ImageSource? source)
        => AppTitleBar.IconSource = source is null ? null : new ImageIconSource { ImageSource = source };

    /// <summary>供主窗口启动画面监听首屏页面就绪（2026-12-26）。</summary>
    internal Microsoft.UI.Xaml.Controls.Frame ShellContentFrame => ContentFrame;

    
    public void Init()
    {
        AppTitleBar.Title = ShellConfig.AppName;
        RestoreBoldTitle();

        var start = StartupPageTag();
        SelectTag(start);
        NavigateTag(start);

        
        
        if (StartupToolId() is { } toolId
            && ToolCatalog.All.FirstOrDefault(t => t.Id == toolId)?.Page is { } page)
        {
            NavigateToTool(page);
        }
    }

    
    private static string? StartupToolId()
    {
        try
        {
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (!arg.StartsWith("--tool=", StringComparison.OrdinalIgnoreCase)) continue;
                var id = arg["--tool=".Length..].Trim();
                if (id.Length > 0) return id;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellPage", "Pages/ShellPage.xaml.cs:528", __ex); }

        return null;
    }

    
    
    
    
    
    
    
    
    
    private static string StartupPageTag()
    {
        try
        {
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (!arg.StartsWith("--page=", StringComparison.OrdinalIgnoreCase)) continue;
                var tag = arg["--page=".Length..].Trim();
                if (tag.Length > 0) return tag;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellPage", "Pages/ShellPage.xaml.cs:556", __ex); }

        return "home";
    }

    
    public void NavigateTo(string tag)
    {
        
        
        
        // 独立窗口型入口：只开窗，不动左侧选中与内容区（2026-12-13）
        if (tag is "changelog" or "settings-migration")
        {
            NavigateTag(tag);
            return;
        }

        SelectTag(tag switch
        {
            "feedback" or "feedback-form" => "about",
            _ => tag,
        });
        NavigateTag(tag);
    }

    
    
    
    
    
    
    
    public void NavigateToSettings(string? section)
    {
        NavigateTo("settings");
        if (ContentFrame.Content is SettingsPage page) page.ActivateSection(section);
    }

    
    
    
    
    
    public void NavigateToExperimental()
    {
        NavigateTo("experimental");
        ExperimentalNav.IsExpanded = true;
    }

    
    
    
    
    public void NavigateToTools()
    {
        NavigateTo("tools");
        ClassroomToolsNav.IsExpanded = true;
        SystemToolsNav.IsExpanded = false;
    }

    
    
    
    
    public void NavigateToClassroomTools()
    {
        NavigateTo("tools-classroom");
        ClassroomToolsNav.IsExpanded = true;
        SystemToolsNav.IsExpanded = false;
    }

    
    public void NavigateToSystemTools()
    {
        NavigateTo("tools-system");
        ClassroomToolsNav.IsExpanded = false;
        SystemToolsNav.IsExpanded = true;
    }

    public void NavigateToUtilityTools()
    {
        NavigateTo("tools-utility");
        ClassroomToolsNav.IsExpanded = false;
        UtilityToolsNav.IsExpanded = true;
        SystemToolsNav.IsExpanded = false;
    }

    
    
    
    
    public void NavigateToTool(Type pageType) => NavigateToTool(pageType, null, viaList: true);

    
    
    
    
    
    
    public void NavigateToTool(Type pageType, object? parameter, bool viaList = true)
    {
        var def = ToolCatalog.All.FirstOrDefault(t => t.Page == pageType);
        // 前瞻功能关闭时工具页整体隐藏（2026-12-26）：--tool= 入口同样不得打开
        if (def is not null && !ToolCatalog.IsAvailable(def))
        {
            NavigateTag("home");
            return;
        }

        SelectTag("tools");
        if (viaList && ContentFrame.CurrentSourcePageType != typeof(ToolsPage))
            NavigateFrame(typeof(ToolsPage));

        
        
        if (def is not null && ToolCarrier.RequestFor(def.WebToolId, pageType, parameter) is { } request)
        {
            NavigateFrame(typeof(ToolHostPage), request);
            return;
        }

        NavigateFrame(pageType, parameter);
    }

    
    
    
    
    
    
    
    public void NavigateToFeedbackForm(string kind, string appId = "")
    {
        SelectTag("feedback");
        // 带软件（从软件详情页的「反馈问题」来）就传请求对象，让表单预填涉及软件；
        // 普通的「选类型 → 表单」仍传类型字符串，行为不变。
        object parameter = appId.Length > 0 ? new Feedback.FormRequest(kind, appId) : kind;
        NavigateFrame(typeof(FeedbackFormPage), parameter);
    }

    
    public void NavigateTag(string tag)
    {
        try
        {
            NavigateTagCore(tag);
        }
        catch (Exception ex)
        {
            
            
            LogNavFailure(tag, ex);
            if (tag != "home")
            {
                try { NavigateTagCore("home"); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellPage", "Pages/ShellPage.xaml.cs:704", __ex); }
            }
        }
    }

    private void NavigateTagCore(string tag)
    {
        var previousTag = CurrentTag;
        CurrentTag = tag;   

        
        
        var toolDef = ToolCatalog.All.FirstOrDefault(t => t.Id == tag);

        // 工具即窗口：Markdown 编辑器是独立窗口，点导航只开窗口，不切内容区。
        // 不切页面就得把选中竖条退回原处，否则导航停在「Markdown 工具」而右边还是上一页。
        if (toolDef?.WindowType is { } windowType)
        {
            try
            {
                if (!SidebarWindowLauncher.TryShow(windowType))
                    AppLog.Warn("nav", $"打开窗口失败：{windowType.Name}");
            }
            catch (Exception ex)
            {
                AppLog.Exception("nav", ex, $"打开窗口 {windowType.Name}");
            }

            CurrentTag = previousTag;
            SelectTag(previousTag);
            return;
        }

        if (toolDef?.Page is not null)
        {
            // 前瞻功能关闭时工具页整体隐藏（2026-12-26）：深链 / 旧入口 / 搜索结果一律回首页
            if (!ToolCatalog.IsAvailable(toolDef))
            {
                CurrentTag = "home";
                SelectTag("home");
                NavigateFrame(HomePageType);
                return;
            }

            
            
            
            
            
            if (ToolCarrier.RequestFor(toolDef.WebToolId, toolDef.Page, null) is { } toolRequest)
                NavigateFrame(typeof(ToolHostPage), toolRequest);
            else
                NavigateFrame(toolDef.Page);
            return;
        }

        switch (tag)
        {
            case "announce":
                
                
                NavigateFrame(typeof(Tools.AnnouncePage));
                return;
            case "submit":
                
                
                
                
                NavigateFrame(typeof(SubmitPage));
                return;
            case "about":
                
                NavigateFrame(typeof(AboutPage));
                return;
            case "feedback":
                NavigateFrame(typeof(FeedbackPage));
                return;
            case "feedback-form":
                
                
                
                NavigateFrame(typeof(FeedbackFormPage));
                return;
            case "downloads":
                NavigateFrame(typeof(DownloadsPage));
                return;
            case "machinecheck":
                NavigateFrame(typeof(MachineCheckPage));
                return;
            case "procguard":
                NavigateFrame(typeof(ProcessGuardPage));
                return;
            case "uninstaller":
                
                NavigateFrame(typeof(UninstallPage));
                return;
            case "startup":
                
                NavigateFrame(typeof(StartupPage));
                return;
            
            
            
            
            
            case "logs":
                NavigateFrame(typeof(LogViewerPage));
                return;
            
            
            
            case "dictionary":
                
                
                NavigateFrame(typeof(DictionaryPage));
                return;
            case "experimental":
                
                NavigateFrame(typeof(ExperimentalPage));
                return;
            case "changelog":
                Views.ChangelogWindow.Show();
                return;
            case "settings-migration":
                Views.Migration.MigrationWindow.Show();
                return;
            case "settings":
                NavigateFrame(typeof(SettingsPage));
                return;
            case "sidebar":
                NavigateFrame(typeof(SidebarLayoutPage));
                return;
            case "sidebar-library":
                NavigateFrame(typeof(SidebarLibraryPage));
                return;
            case "sidebar-apps":
                NavigateFrame(typeof(SidebarAppsPage));
                return;
            case "sidebar-look":
                NavigateFrame(typeof(SidebarLookPage));
                return;
            case "sidebar-tools":
                NavigateFrame(typeof(SidebarToolsPage));
                return;
            case "tools-classroom":
                NavigateFrame(typeof(ToolsPage), "classroom");
                return;
            case "tools-utility":
                NavigateFrame(typeof(ToolsPage), "utility");
                return;
            case "tools-system":
                NavigateFrame(typeof(ToolsPage), "system");
                return;
            case "apps":
                NavigateFrame(typeof(SoftwarePage), "");
                return;
            case "hubai":
                
                NavigateFrame(typeof(HubAiPage));
                return;
            case "docs":
                
                NavigateFrame(typeof(DocLibraryPage));
                return;
            case "hubai-settings":
                
                NavigateFrame(typeof(HubAiSettingsPage));
                return;
            case "home":
            default:
                if (tag.StartsWith("cat:", StringComparison.Ordinal))
                    NavigateFrame(typeof(SoftwarePage), tag.Substring(4));
                else
                    NavigateFrame(HomePageType);
                return;
        }
    }

    /// <summary>
    /// 首页进哪一页：由「Mercury 前瞻功能 → 主页新版」开关决定（2026-12-20，v1.3 清单 12–16）。
    /// 旧 <see cref="WelcomePage"/> 保持冻结不动；关开关即回到旧页。
    /// </summary>
    private static Type HomePageType =>
        Services.FeatureGate.IsEnabled(Services.FeatureGateKeys.HomeV2)
            ? typeof(WelcomePageV2)
            : typeof(WelcomePage);

    
    private static void LogNavFailure(string tag, Exception ex)
    {
        try
        {
            Core.AppLog.Error("crash", $"导航到「{tag}」失败: {ex}");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellPage", "Pages/ShellPage.xaml.cs:880", __ex); }
    }

    private void SelectTag(string tag)
    {
        
        
        
        
        
        foreach (var top in AllTopItems())
        {
            if ((top.Tag as string) != tag) continue;

            if (top.MenuItems.Count > 0)
            {
                
                Nav.SelectedItem = null;
                foreach (var item in AllNavigationItems()) item.IsSelected = false;
                top.IsSelected = true;
            }
            else
            {
                
                foreach (var item in AllNavigationItems())
                    if (item.MenuItems.Count > 0) item.IsSelected = false;
                Nav.SelectedItem = top;
            }
            return;
        }

        
        
        foreach (var top in AllTopItems())
        {
            foreach (var child in top.MenuItems.OfType<NavigationViewItem>())
            {
                if ((child.Tag as string) != tag) continue;

                top.IsExpanded = true;
                Nav.SelectedItem = child;
                return;
            }
        }

        // 这个页面没有对应导航项（「任务进行」已搬到标题栏、或外部直达页）：
        // 清掉上一页留下的竖条，别让它停在错误的位置。
        Nav.SelectedItem = null;
        foreach (var item in AllNavigationItems()) item.IsSelected = false;
    }

    
    private IEnumerable<NavigationViewItem> AllNavigationItems()
    {
        foreach (var top in AllTopItems())
        {
            yield return top;
            foreach (var child in top.MenuItems.OfType<NavigationViewItem>()) yield return child;
        }
    }

    
    private IEnumerable<NavigationViewItem> AllTopItems()
        => Nav.MenuItems.OfType<NavigationViewItem>()
              .Concat(Nav.FooterMenuItems.OfType<NavigationViewItem>());

    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem item) return;

        
        if (item.Tag is not string tag || tag.Length == 0) return;

        // 分组标题（侧边栏）点了只展开，不切页面；Tag 只用来在回退时同步选中竖条。
        if (!item.SelectsOnInvoked && item.MenuItems.Count > 0) return;

        NavigateTo(tag);
    }

    
    
    
    
    
    
    
    
    
    
    

    private List<SearchHit> _hits = new();
    private string _lastOpenedKey = "";
    private DateTime _lastOpenedAt = DateTime.MinValue;

    private void InitSearch()
    {
        
        
        
        RootGrid.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        
        var accel = new KeyboardAccelerator { Key = VirtualKey.K, Modifiers = VirtualKeyModifiers.Control };
        accel.Invoked += (_, e) =>
        {
            e.Handled = true;
            FocusSearch();
        };
        RootGrid.KeyboardAccelerators.Add(accel);
    }

    
    private void FocusSearch()
    {
        
        if (FindDescendant<TextBox>(SearchBox) is { } input) input.Focus(FocusState.Programmatic);
        else SearchBox.Focus(FocusState.Programmatic);

        RefreshResults();
    }

    
    
    
    private void AppTitleBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width;
        SearchBox.Width = w >= 1100 ? 460d : w >= 880 ? 360d : w >= 720 ? 260d : 150d;
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        
        
        if (args.Reason == AutoSuggestionBoxTextChangeReason.SuggestionChosen) return;

        
        
        RefreshResults();
    }

    
    private void RefreshResults()
    {
        var query = SearchBox.Text ?? "";
        _hits = SearchIndex.Query(query).SelectMany(g => g.Hits).ToList();

        SearchBox.ItemsSource = _hits;
        SearchBox.IsSuggestionListOpen = _hits.Count > 0;
    }

    
    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is not SearchHit hit) return;
        sender.IsSuggestionListOpen = false;
        OpenHit(hit);
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        
        if (args.ChosenSuggestion is SearchHit hit) OpenHit(hit);
        else if (_hits.Count > 0) OpenHit(_hits[0]);
    }

    private void OpenHit(SearchHit hit)
    {
        
        
        var now = DateTime.UtcNow;
        if (hit.Key == _lastOpenedKey && (now - _lastOpenedAt).TotalMilliseconds < 600) return;
        _lastOpenedKey = hit.Key;
        _lastOpenedAt = now;

        switch (hit.Kind)
        {
            case SearchHitKind.App:
                NavigateToApp(hit.Key);
                break;

            case SearchHitKind.Doc:
                NavigateToDocArticle(hit.Key);
                break;

            default:
                
                if (hit.Target == "submit")
                {
                    ClassSoftwareHub.Desktop.Views.Submit.SubmitWizardWindow.Show();
                    break;
                }
                NavigateTo(hit.Target);
                break;
        }
    }

    
    
    
    
    public void NavigateToDocArticle(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SelectTag("docs");
        NavigateFrame(typeof(DocArticlePage), id);
    }

    
    
    
    
    private void NavigateToApp(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SelectTag("apps");
        NavigateFrame(typeof(DetailPage), id);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) return hit;
            if (FindDescendant<T>(child) is { } deep) return deep;
        }
        return null;
    }
}
