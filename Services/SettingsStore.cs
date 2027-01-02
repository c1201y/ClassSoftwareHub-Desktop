using System.Text.Json;
using System.Text.Json.Serialization;
using ClassSoftwareHub.Desktop.Core.Dictionary;

namespace ClassSoftwareHub.Desktop.Services;






public static class SidebarFooterKeys
{
    public const string Fold = "fold";          
    public const string Pin = "pin";            
    public const string Reset = "reset";        
    public const string Hide = "hide";          
    public const string OpenApp = "openapp";    

    public static readonly string[] All = { Fold, Pin, Reset, Hide, OpenApp };
}


public sealed class AppSettings
{
    
    
    
    
    
    
    
    
    public string Backdrop { get; set; } = "mica";         
    public string Theme { get; set; } = "system";              
    
    public bool SplitTheme { get; set; }
    
    public string ExternalTheme { get; set; } = "system";

    public bool AlwaysOnTop { get; set; }

    /// <summary>
    /// 置顶守卫档位，取值见 <see cref="TopmostGuardModes"/>（2026-12-06）。
    /// 默认「窗口层级变化时」：既不会每秒打扰系统，也能在别的东西抢顶层后立刻拉回来。
    /// </summary>
    public string TopmostGuardMode { get; set; } = TopmostGuardModes.ZOrder;
    public bool AutoStart { get; set; }
    
    public bool MinimizeOnStart { get; set; }
    public bool TelemetryEnabled { get; set; }                 
    public bool TelemetryAsked { get; set; }

    
    public bool CloseToTray { get; set; } = true;

    /// <summary>
    /// 启动时显示启动画面（2026-12-27 加，默认开）。关闭后启动流程不变，改加载空白占位图，
    /// 屏幕上看不到启动画面。
    /// </summary>
    public bool LaunchSplashEnabled { get; set; } = true;

    
    
    
    
    
    
    public bool TrayHideHintShown { get; set; }

    

    public const string DefaultHotkeyShow = "Ctrl+Alt+0";
    public const string DefaultHotkeyAnnounce = "Ctrl+Alt+1";
    public const string DefaultHotkeyTimer = "Ctrl+Alt+2";
    public const string DefaultHotkeyPptTouch = "Ctrl+Alt+3";
    public const string DefaultHotkeyFileSearch = "Ctrl+Alt+4";

    
    public bool HotkeysEnabled { get; set; } = true;

    
    public string HotkeyShow { get; set; } = DefaultHotkeyShow;

    
    public string HotkeyAnnounce { get; set; } = DefaultHotkeyAnnounce;

    
    public string HotkeyTimer { get; set; } = DefaultHotkeyTimer;

    
    public string HotkeyPptTouch { get; set; } = DefaultHotkeyPptTouch;

    public string HotkeyFileSearch { get; set; } = DefaultHotkeyFileSearch;

    /// <summary>
    /// 文件快搜的索引范围（不带反斜杠的盘符，如 "C:"）。
    /// 空数组 = 所有已就绪的固定盘与可移动盘（默认）。
    /// </summary>
    public string[] FileSearchDrives { get; set; } = Array.Empty<string>();

    
    
    
    
    
    
    
    
    
    public string BadgeSinceVersion { get; set; } = "";

    
    public string BadgeSinceUtc { get; set; } = "";

    
    public bool PaletteOnTop { get; set; } = true;

    
    public int PaletteX { get; set; } = -99999;
    public int PaletteY { get; set; } = -99999;

    
    
    
    
    public int PalettePosVersion { get; set; }

    
    public string PaletteTool { get; set; } = "pick-number";

    
    public bool SidebarEnabled { get; set; } = true;

    
    
    
    
    
    
    
    
    public string SidebarEdge { get; set; } = "right";

    
    
    
    
    
    
    
    
    
    
    
    public string SidebarMode { get; set; } = "dock";

    
    
    
    
    
    
    
    
    
    public string SidebarDropAnim { get; set; } = "dip";

    
    
    
    
    
    
    
    
    public double SidebarPosRatio { get; set; } = -1;

    
    
    
    
    public string SidebarFreeEdge { get; set; } = "right";

    
    
    
    
    public bool SidebarPinned { get; set; }

    /// <summary>灵动岛锚点（v1.3 开发清单 17）：top-center / left-center / right-center / top-left / top-right。</summary>
    public string IslandAnchor { get; set; } = "top-center";

    /// <summary>灵动岛单击后的淡化状态（true = 约 35% 不透明度）。</summary>
    public bool IslandDimmed { get; set; }

    /// <summary>悬浮按钮位置（物理像素；-99999 = 还没放过，按主屏右下角给默认）。</summary>
    public int FloatingButtonX { get; set; } = -99999;
    public int FloatingButtonY { get; set; } = -99999;

    
    
    
    
    public string[] SidebarModuleIds { get; set; } = { "pick-number", "timer", "stopwatch", "clock" };

    
    
    
    
    
    
    
    
    
    
    public bool SidebarLongLabels { get; set; } = true;

    
    
    
    
    
    public string SubjectToolsLastTool { get; set; } = "function-plot";

    
    
    
    
    
    
    
    
    public string[] SidebarFooterHidden { get; set; } = Array.Empty<string>();

    
    
    
    
    
    
    public bool SidebarFooterEnabled { get; set; } = true;

    /// <summary>资源管理器右键菜单（2026-11-21 加，默认开）。</summary>
    public bool ShellMenuEnabled { get; set; } = true;

    /// <summary>插入 U 盘时在屏幕右下角显示浮窗（2026-12-25 加，默认开）。</summary>
    public bool UsbFlyoutEnabled { get; set; } = true;

    /// <summary>U 盘浮窗里列出最近 30 天内修改的文档（2026-12-25 加，默认开）。</summary>
    public bool UsbRecentFilesEnabled { get; set; } = true;

    /// <summary>
    /// U 盘贴边气泡停靠位置（2026-12-25 加）：<c>right:0.78</c> 形式，
    /// 边为 left/right/top/bottom，数值是沿边方向 0~1 的比例；空 = 默认右下。
    /// </summary>
    public string UsbBubbleDock { get; set; } = "";

    /// <summary>
    /// U 盘贴边气泡大小（2026-12-25 加）：<c>small</c>（默认）/ <c>medium</c> / <c>large</c>，
    /// 分别对应 40 / 52 / 64 dip。
    /// </summary>
    public string UsbBubbleSize { get; set; } = "small";

    /// <summary>
    /// U 盘物理接口在屏幕边沿的位置（2026-12-26 加）：<c>bottom:0.84</c> 形式，
    /// 边为 left/right/top/bottom，数值是沿边 0~1 的比例。默认屏幕下边靠右。
    /// </summary>
    public string UsbPortPosition { get; set; } = "bottom:0.84";

    /// <summary>
    /// 端口防撞提醒（2026-12-26 加，默认开）：插入 U 盘时从接口位置发出流光并弹出防撞提醒卡片。
    /// 与「显示浮窗」互相独立，各自有开关。
    /// </summary>
    public bool UsbPortReminderEnabled { get; set; } = true;

    /// <summary>
    /// 让 Win11 用 Windows 10 那套经典右键菜单（2026-11-29 加，默认关）。
    /// 为什么要这个开关：Win11 的新菜单只认 IExplorerCommand + 包标识 + 签名证书，
    /// 纯注册表的 shell 动词一律被收进「显示更多选项」—— 这是系统的设计，改不了。
    /// 打开后整个资源管理器的右键菜单回到 Win10 样式，所有动词直接可见。
    /// ⛔ 改的是 HKCU\Software\Classes\CLSID\{86ca1aa0-…}\InprocServer32，属于全局设置，可逆。
    /// </summary>
    public bool ClassicShellMenu { get; set; } = false;

    
    
    
    
    
    
    
    
    
    
    
    
    
    public string SidebarDensity { get; set; } = "compact";

    
    
    
    
    
    
    
    
    public string SidebarExpandedDensity { get; set; } = "standard";

    
    
    
    
    
    
    public int SidebarColumns { get; set; } = 3;

    /// <summary>
    /// 快捷应用栏的位置：left = 工具左边一列，top = 工具上方一行。
    /// 仅贴靠屏幕左右两边时有效；贴上下边固定是「工具 / 应用 / 操作按钮」三段。
    /// </summary>
    public string SidebarPinnedPosition { get; set; } = "left";

    
    
    
    
    
    
    
    
    public int SidebarCollapsedGap { get; set; } = 6;

    
    
    
    
    
    
    
    
    
    public double SidebarHeightRatio { get; set; } = 0.75;

    
    
    
    
    
    
    
    
    public bool SidebarHeightAuto { get; set; } = true;

    
    
    
    
    
    
    
    
    
    public string ShutdownMode { get; set; } = "slide";

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    public bool HubAiEnabled { get; set; } = true;

    
    
    
    
    
    public string HubAiProvider { get; set; } = "deepseek";

    
    public string HubAiBaseUrl { get; set; } = "https://api.deepseek.com/v1";

    
    public string HubAiModel { get; set; } = "deepseek-v4-flash";

    
    
    
    
    
    public bool HubAiThinking { get; set; } = true;

    
    public string HubAiEffort { get; set; } = "high";

    
    
    
    
    public string UserDisplayName { get; set; } = "";

    
    
    
    
    
    public System.Collections.Generic.List<HubAi.AiModelEntry> HubAiModels { get; set; } = new();

    
    public string? HubAiActiveModelId { get; set; }

    
    public bool HubAiHistoryCollapsed { get; set; }

    
    
    
    
    public bool HubAiWebEnabled { get; set; }

    
    
    
    
    
    
    public string HubAiLastSessionId { get; set; } = "";

    
    
    
    
    
    
    
    
    
    public bool HubAiToolsEnabled { get; set; }

    
    
    
    
    
    
    
    public int SidebarModulesRevision { get; set; }

    
    
    
    
    
    
    
    
    
    public string[] NavTopLevel { get; set; } = Array.Empty<string>();

    
    public string[] NavSecondLevel { get; set; } = Array.Empty<string>();

    
    
    

    public string WebView2MissingChoice { get; set; } = "";    

    
    public bool ShotAutoSave { get; set; } = true;
    
    public string ShotSaveDir { get; set; } = "";

    
    public string UpdateChannel { get; set; } = Core.ShellConfig.DefaultUpdateChannel;

    
    public bool UpdateChannelSetByUser { get; set; }

    
    public long LastUpdateCheck { get; set; }

    
    public string SkipUpdateVersion { get; set; } = "";

    
    public bool AutoCheckUpdate { get; set; } = true;

    /// <summary>
    /// 发现更新后在后台静默下载，不再弹询问窗（2026-12-05）。
    /// 下载仍然走「任务进行」页，可随时取消；下完是否自动装由 <see cref="UpdateInstallMode"/> 决定。
    /// </summary>
    public bool AutoDownloadUpdate { get; set; } = true;

    /// <summary>
    /// 下载完成后的安装时机，取值见 <see cref="Updating.UpdateInstallModes"/>（2026-12-05）。
    /// 默认下次启动时安装（2026-12-06 定）：装的时候不显示窗口，也不打断正在做的事。
    /// </summary>
    public string UpdateInstallMode { get; set; } = Updating.UpdateInstallModes.OnNextLaunch;

    /// <summary>
    /// 「自动下载 / 安装时机」的新默认值是否已经种过（2026-12-06）。
    /// 老配置里写的是旧默认（关 / 手动），靠这个标记只改一次；用户之后自己改的不再覆盖。
    /// </summary>
    public bool UpdateAutoPrefsSeeded { get; set; }

    
    
    
    
    
    public int InstallerKeepCount { get; set; } = 3;

    
    
    
    
    
    public int CacheKeepCount { get; set; } = 3;

    
    
    
    
    
    public int LogKeepDays { get; set; } = 7;

    
    
    
    
    public string UpdatePendingPath { get; set; } = "";

    
    public string UpdatePendingTag { get; set; } = "";

    /// <summary>
    /// 上一次向用户展示更新日志时对应的版本号（2026-12-13）。
    /// 升级后首次真正打开主界面时，凭它判断要不要自动弹更新日志；
    /// 全新安装不弹，只记下当前版本，免得新装也报「本次更新」。
    /// </summary>
    public string LastChangelogVersion { get; set; } = "";

    
    
    
    
    
    
    
    
    public bool AutoDeletePackage { get; set; }

    
    
    
    
    public bool AutoOpenExtractFolder { get; set; } = true;

    
    public string AppCardView { get; set; } = "tile";
    public bool WebTransparent { get; set; } = true;
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 820;

    
    public int WindowLeft { get; set; } = int.MinValue;

    
    public int WindowTop { get; set; } = int.MinValue;

    
    public bool WindowMaximized { get; set; }
    public double WebZoom { get; set; } = 1.0;
    public string LastUrl { get; set; } = "";

    
    public string TitleBarTint { get; set; } = "";

    
    
    
    
    public bool NativeCaptionRegions { get; set; } = false;

    
    
    
    
    
    public string TimerAlarmPath { get; set; } = "";

    
    
    
    
    

    
    
    
    
    
    
    
    
    
    
    
    
    public string GithubDownloadRoute { get; set; } = GithubRoutes.SelfHosted;

    /// <summary>
    /// GitHub 本地加速的运行开关（页面最上面的总开关，2026-12-26 与前瞻功能开关分离）：
    /// 仅本次运行有效，程序启动与退出时都会复位为关闭；页面与导航项是否出现仍由前瞻功能开关决定。
    /// </summary>
    public bool LocalProxyEnabled { get; set; }

    /// <summary>
    /// GitHub 本地加速的加速模式（2026-12-26 会话态）：<c>software</c>（默认）/ <c>global</c>。
    /// 不跨启动保留，实际运行模式由 <c>LocalProxyService.Mode</c> 统一归一化为软件加速或全局加速。
    /// </summary>
    public string LocalProxyMode { get; set; } = "software";

    /// <summary>
    /// 全局加速开启前，本机是否原本设置了自动代理脚本（AutoConfigURL）。
    /// 与 <see cref="LocalProxyAutoConfigBackup"/> 一起用于关闭全局加速 / 异常退出后的还原。
    /// </summary>
    public bool LocalProxyAutoConfigBackupValid { get; set; }

    /// <summary>全局加速开启前本机原有的自动代理脚本地址（原样保存，关闭时写回）。</summary>
    public string LocalProxyAutoConfigBackup { get; set; } = "";

    
    
    
    
    
    
    
    
    
    
    
    
    public string DownloadFolder { get; set; } = "";

    

    
    public bool AnnounceEnabled { get; set; }

    
    public int AnnounceIntervalSec { get; set; } = 30;

    
    public bool AnnounceQuietMode { get; set; }

    
    public bool AnnounceSpeakText { get; set; } = true;

    
    
    
    
    public string AnnounceDefaultView { get; set; } = "receive";

    
    
    
    
    
    public string AnnounceLabel { get; set; } = "";

    
    public bool AnnounceLanEnabled { get; set; }

    
    public System.Collections.Generic.List<AnnounceSavedPeer> AnnounceSavedPeers { get; set; } = new();

    
    
    
    
    public System.Collections.Generic.List<AnnounceBinder> AnnounceBinders { get; set; } = new();

    
    public System.Collections.Generic.List<PendingUnbind> AnnouncePendingUnbinds { get; set; } = new();

    
    
    
    
    public string AnnounceAnimation { get; set; } = "typewriter";

    
    public string AnnounceSoundPath { get; set; } = "";

    
    
    
    
    
    
    
    
    
    
    public int OobeState { get; set; } = OobeStates.Unknown;

    public string OobeDraftJson { get; set; } = "";

    public int OobePendingStep { get; set; }

    
    
    
    
    
    
    
    
    
    public string DictionarySource { get; set; } = "offline-first";


    
    public System.Collections.Generic.List<PinnedApp> PinnedApps { get; set; } = new();

    public System.Collections.Generic.Dictionary<string, string> SidebarAppHotkeys { get; set; } = new();

    
    public string HubAiTemplate { get; set; } = "default";

    
    public List<string> DictionaryHistory { get; set; } = new();

    /// <summary>查询历史的时间戳（ISO 文本），与 DictionaryHistory 按索引一一对应；旧存档缺项按当前时间补齐。</summary>
    public List<string> DictionaryHistoryAt { get; set; } = new();

    /// <summary>单词收藏夹树（默认收藏夹 + 用户自建一级/二级夹，带收藏日期）。</summary>
    public DictionaryFavoritesRoot DictionaryFavorites { get; set; } = new();

    // Markdown 工具编辑区字体（2026-11-28）：空串表示用默认族名，字号 0 表示默认。
    public string MarkdownEditorFont { get; set; } = "";

    public double MarkdownEditorFontSize { get; set; }

    /// <summary>
    /// 功能开关表（2026-12-19，v1.3 开发清单 01）：键见 <see cref="FeatureGateKeys"/>，值为 "on" / "off"。
    /// 走 <see cref="FeatureSwitchMapConverter"/> 容错：单值损坏只当关闭，不拖垮整份设置。
    /// ⛔ 业务代码不要直接读这张表，统一走 <see cref="FeatureGate"/>。
    /// </summary>
    [JsonConverter(typeof(FeatureSwitchMapConverter))]
    public Dictionary<string, string> FeatureSwitches { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>功能开关的迁移代次（2026-12-19）。只增不重跑，旧配置读入后由 <c>EnsureFeatureGates</c> 补齐。</summary>
    public int FeatureGateRevision { get; set; }
}


public sealed class PinnedApp
{
    public string Id { get; set; } = "";

    
    public string Name { get; set; } = "";

    
    public string Path { get; set; } = "";

    
    public string Arguments { get; set; } = "";
}


public static class OobeStates
{
    
    public const int Unknown = 0;

    
    public const int Pending = 1;

    
    public const int Done = 2;
}


public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly object SaveGate = new();

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassSoftwareHub");

    public string FilePath { get; } = Path.Combine(Dir, "settings.json");

    public AppSettings Current { get; private set; } = new();

    
    public void Replace(AppSettings settings)
    {
        Current = settings;
        // 导入/整份替换语义（2027-01-02 审计 BUG-1）：不能被 _loadFailed 的「以磁盘为底」合并分支
        // 冲掉，也不能把旧基准的差异重放进来 —— 显式退出保护态后直接写。
        _loadFailed = false;
        _loadBaselineJson = "";
        EnsureNewSidebarModules();
        MigrateSidebarFooter();
        EnsureFeatureGates();
        Save();
    }

    
    
    
    
    
    
    
    private bool _loadFailed;

    /// <summary>
    /// 进入 <see cref="_loadFailed"/> 保护态那一刻内存设置的 JSON 快照（2027-01-02 审计 BUG-1）。
    /// 下次保存时用它算出「加载后改了什么」，把这些改动重放到磁盘内容上再写，而不是整份替换内存。
    /// </summary>
    private string _loadBaselineJson = "";

    public void Load()
    {
        try
        {
            var json = ReadTolerant();
            if (json is not null)
                Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts) ?? new AppSettings();
            _loadFailed = false;
        }
        catch (JsonException)
        {
            // ⚠️ 主文件坏了先试 .bak（2026-11-27）：每次保存都用 File.Replace 留了一份备份，
            //    原来坏了就直接退回默认值 —— 教室机断一次电，用户的模块清单、快捷应用、
            //    班级名单全没了，还得重配。有备份就该先用备份。
            KeepCorruptCopy();

            var restored = TryRestoreFromBak(out var bakStatus);
            if (restored is not null)
            {
                Current = restored;
                Log("设置文件损坏，已从 .bak 备份恢复");
                _loadFailed = false;
            }
            else
            {
                Current = new AppSettings();
                // 只有「.bak 就在那儿却读不出来」才保持闸门 —— 那可能是杀软正扫着它，
                // 这会儿用默认值覆盖会把唯一的好备份冲掉。备份本来就不存在、或读到了但
                // 内容也是坏的，就没有可保护的东西，允许重建（损坏主文件已存成 .bad）。
                _loadFailed = bakStatus == "ioerror";
                Log(_loadFailed
                    ? "设置文件损坏、.bak 暂时读不到，本次保留原文件不动"
                    : "设置文件与备份都不可用，已留 .bad 快照，用默认值重建");
            }
        }
        catch (Exception ex)
        {
            
            _loadFailed = true;
            Log($"读取设置失败，本次不覆盖原文件: {ex.Message}");
        }

        
        
        if (!Current.UpdateChannelSetByUser)
            Current.UpdateChannel = Core.ShellConfig.DefaultUpdateChannel;

        
        if (!_loadFailed)
        {
            EnsureNewSidebarModules();
            MigrateSidebarFooter();
            EnsureFeatureGates();
            SeedUpdateAutoPrefs();
        }
        else
        {
            // 2027-01-02 审计 BUG-1：读失败时 Current 是默认值（或读之前的内容），
            // 记一份此刻的快照；下次保存时只把相对它的改动重放到磁盘内容上。
            _loadBaselineJson = JsonSerializer.Serialize(Current, JsonOpts);
        }
    }

    /// <summary>
    /// 功能开关的迁移与清洗（2026-12-19，v1.3 开发清单 01）。
    ///
    /// <para>
    /// 旧配置里没有 <see cref="AppSettings.FeatureSwitches"/>：只补上总开关 = 关闭，
    /// 其余子项保持「未写入」，由 <see cref="FeatureGate.IsEnabled"/> 取各自默认值 ——
    /// 总开关关闭时全部为关，打开后仅侧栏新版默认为开。已有配置的旧字段一律不动。
    /// </para>
    /// <para>
    /// 值只认 "on" / "off"：其余写法（含损坏值）按关闭写回。重复执行结果不变（幂等）。
    /// 未知键保持原样（可能是更新版本留下的），读取时本来就会忽略。
    /// </para>
    /// </summary>
    private void EnsureFeatureGates()
    {
        var changed = false;

        var map = Current.FeatureSwitches;
        if (map is null)
        {
            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Current.FeatureSwitches = map;
            changed = true;
        }

        if (Current.FeatureGateRevision < 1)
        {
            if (!map.ContainsKey(FeatureGateKeys.Master))
            {
                map[FeatureGateKeys.Master] = FeatureGate.Off;
                changed = true;
            }

            Current.FeatureGateRevision = 1;
            changed = true;
        }

        foreach (var key in map.Keys.ToList())
        {
            var value = map[key];
            if (string.Equals(value, FeatureGate.On, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(value, FeatureGate.Off, StringComparison.OrdinalIgnoreCase)) continue;
            map[key] = FeatureGate.Off;
            changed = true;
        }

        if (changed) Save();
    }

    /// <summary>
    /// 2026-12-06：把「自动下载更新」和「安装时机」的默认值改成 开 / 下次启动时安装。
    ///
    /// <para>
    /// 只种一次。老配置里已经写死了旧默认（关 / 手动），光改属性初始值对它们不生效；
    /// 而用户之后自己改过的值不能再被覆盖，所以靠 <see cref="Current"/> 的
    /// <c>UpdateAutoPrefsSeeded</c> 标记区分「从没设过」和「用户选过」。
    /// </para>
    /// </summary>
    private void SeedUpdateAutoPrefs()
    {
        if (Current.UpdateAutoPrefsSeeded) return;

        Current.UpdateAutoPrefsSeeded = true;

        if (!Current.AutoDownloadUpdate) Current.AutoDownloadUpdate = true;

        if (Updating.UpdateInstallModes.Parse(Current.UpdateInstallMode) == Updating.UpdateInstallModes.Manual)
            Current.UpdateInstallMode = Updating.UpdateInstallModes.OnNextLaunch;

        try { Save(); }
        catch (Exception ex) { Log($"写入更新选项默认值失败: {ex.Message}"); }
    }

    
    
    
    
    
    
    
    private void MigrateSidebarFooter()
    {
        if (Current.SidebarFooterEnabled) return;      

        var hidden = (Current.SidebarFooterHidden ?? Array.Empty<string>()).ToList();
        foreach (var key in SidebarFooterKeys.All)
            if (!hidden.Contains(key)) hidden.Add(key);

        Current.SidebarFooterHidden = hidden.ToArray();
        Current.SidebarFooterEnabled = true;           
        Save();
    }

    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    private void EnsureNewSidebarModules()
    {
        var changed = false;

        if (Current.SidebarModulesRevision < 1)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                if (!list.Contains("volume"))
                {
                    var at = list.FindIndex(id => Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);
                    if (at < 0) list.Add("volume");
                    else list.Insert(at, "volume");
                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 1;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 2)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                if (!list.Contains("brightness"))
                {
                    var at = list.IndexOf("volume");                       
                    if (at >= 0) list.Insert(at + 1, "brightness");
                    else
                    {
                        at = list.FindIndex(id => Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);
                        if (at < 0) list.Add("brightness");
                        else list.Insert(at, "brightness");
                    }
                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 2;
            changed = true;
        }

        
        
        
        if (Current.SidebarModulesRevision < 4)
        {
            
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                var removed = list.RemoveAll(id => id is "keyboard");
                if (removed > 0)
                {
                    Current.SidebarModuleIds = list.ToArray();
                    Log($"侧边栏清单已剔除 {removed} 个下线模块（虚拟键盘）");
                }
            }
            catch (Exception ex)
            {
                Log($"清理下线模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 4;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 5)
        {
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                var at = list.FindIndex(id => Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);

                foreach (var id in new[] { "taskmgr", "security", "clipboard" })
                {
                    if (list.Contains(id)) continue;            
                    if (at < 0) { list.Add(id); at = list.Count; }
                    else { list.Insert(at, id); at++; }
                }

                Current.SidebarModuleIds = list.ToArray();
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 5;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 6)
        {
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                if (!list.Contains("killseewo"))
                {
                    var last = list.FindLastIndex(id => Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);
                    if (last < 0) list.Add("killseewo");
                    else list.Insert(last + 1, "killseewo");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 6;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 7)
        {
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                if (!list.Contains("subject-tools"))
                {
                    var at = list.FindIndex(id =>
                    {
                        var kind = Data.SidebarModules.Find(id)?.Kind;
                        return kind is not (Data.SidebarModuleKinds.Palette
                            or Data.SidebarModuleKinds.Page
                            or Data.SidebarModuleKinds.Window);
                    });

                    if (at < 0) list.Add("subject-tools");
                    else list.Insert(at, "subject-tools");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 7;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 8)
        {
            
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                string[] wanted = { "subject-function", "subject-equation", "subject-chemistry" };

                var legacy = list.IndexOf("subject-tools");
                if (legacy >= 0)
                {
                    list.RemoveAt(legacy);
                    list.InsertRange(legacy, wanted.Where(id => !list.Contains(id)));
                }

                foreach (var id in wanted)
                {
                    if (list.Contains(id)) continue;

                    var at = list.FindIndex(x =>
                    {
                        var kind = Data.SidebarModules.Find(x)?.Kind;
                        return kind is not (Data.SidebarModuleKinds.Palette
                            or Data.SidebarModuleKinds.Page
                            or Data.SidebarModuleKinds.Window);
                    });

                    if (at < 0) list.Add(id);
                    else list.Insert(at, id);
                }

                Current.SidebarModuleIds = list.ToArray();
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 8;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 9)
        {
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                if (!list.Contains("shutdown"))
                {
                    var at = list.IndexOf("cancelshutdown");
                    if (at < 0) list.Add("shutdown");
                    else list.Insert(at, "shutdown");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 9;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 10)
        {
            
            
            
            
            
            Current.SidebarModulesRevision = 10;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 11)
        {
            
            
            
            
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                var kept = list.Where(id => Data.SidebarModules.Find(id) is not null).ToList();

                if (kept.Count != list.Count)
                {
                    Log($"清理侧边栏存档里已删除的模块：{string.Join(", ", list.Except(kept))}");
                    Current.SidebarModuleIds = kept.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"清理侧边栏模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 11;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 12)
        {
            
            
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();

                var at = list.FindIndex(id => Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);
                foreach (var id in new[] { "explorer", "run", "osk", "lock" })
                {
                    if (list.Contains(id)) continue;            
                    if (at < 0) { list.Add(id); at = list.Count; }
                    else { list.Insert(at, id); at++; }
                }

                if (!list.Contains("ppttouch")) list.Add("ppttouch");

                Current.SidebarModuleIds = list.ToArray();
            }
            catch (Exception ex)
            {
                Log($"补侧边栏新模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 12;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 13)
        {
            
            
            
            
            
            
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                var at = list.IndexOf("quickmenu");

                if (at >= 0)
                {
                    list.RemoveAt(at);

                    var slot = at;
                    foreach (var id in new[] { "explorer", "run", "osk", "lock" })
                    {
                        if (list.Contains(id)) continue;
                        list.Insert(slot, id);
                        slot++;
                    }

                    if (!list.Contains("ppttouch")) list.Add("ppttouch");

                    Current.SidebarModuleIds = list.ToArray();
                    Log("侧边栏清单已从「快捷入口」拆回四颗入口 + PPT 触控");
                }
            }
            catch (Exception ex)
            {
                Log($"收拾侧边栏「快捷入口」失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 13;
            changed = true;
        }

        if (Current.SidebarModulesRevision < 14)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (Current.PinnedApps is { Count: > 0 } && !list.Contains("pinned-apps"))
                {
                    list.Insert(0, "pinned-apps");
                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏快捷应用模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 14;
            changed = true;
        }

        // 2026-11-21：Markdown 写作进侧边栏，排在其它独立窗口模块之后。
        if (Current.SidebarModulesRevision < 15)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("tool-markdown"))
                {
                    var at = list.FindLastIndex(id =>
                        Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Window);

                    if (at < 0) list.Insert(0, "tool-markdown");
                    else list.Insert(at + 1, "tool-markdown");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏 Markdown 模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 15;
            changed = true;
        }

        // 2026-11-21：二维码分享也进侧边栏，与 Markdown 一样是独立窗口。
        if (Current.SidebarModulesRevision < 16)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("tool-qrcode"))
                {
                    var at = list.IndexOf("tool-markdown");
                    if (at >= 0) list.Insert(at + 1, "tool-qrcode");
                    else list.Add("tool-qrcode");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏二维码模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 16;
            changed = true;
        }

        
        // 2026-11-28：文件快搜进侧边栏，与其它独立窗口模块并排。
        if (Current.SidebarModulesRevision < 17)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("file-search"))
                {
                    var at = list.FindLastIndex(id =>
                        Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Window);

                    if (at < 0) list.Insert(0, "file-search");
                    else list.Insert(at + 1, "file-search");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏文件快搜模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 17;
            changed = true;
        }

        // 2026-11-28：自由视角进侧边栏，排在文件快搜后面（独立窗口）。
        if (Current.SidebarModulesRevision < 18)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("free-view"))
                {
                    var at = list.IndexOf("file-search");
                    if (at >= 0) list.Insert(at + 1, "free-view");
                    else
                    {
                        at = list.FindLastIndex(id =>
                            Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Window);

                        if (at < 0) list.Insert(0, "free-view");
                        else list.Insert(at + 1, "free-view");
                    }

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏自由视角模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 18;
            changed = true;
        }

        // 2026-12-06：新增「重启文件资源管理器」，排在「文件资源管理器」后面
        //（它是同一个东西的补救手段，紧挨着放才好找）。
        if (Current.SidebarModulesRevision < 19)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("restart-explorer"))
                {
                    var at = list.IndexOf("explorer");
                    if (at >= 0) list.Insert(at + 1, "restart-explorer");
                    else
                    {
                        at = list.FindLastIndex(id =>
                            Data.SidebarModules.Find(id)?.Kind == Data.SidebarModuleKinds.Action);

                        if (at < 0) list.Insert(0, "restart-explorer");
                        else list.Insert(at + 1, "restart-explorer");
                    }

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏重启资源管理器模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 19;
            changed = true;
        }

        // 2026-12-25：U 盘工具进侧边栏（主窗口页面型模块），排在二维码分享后面。
        if (Current.SidebarModulesRevision < 20)
        {
            try
            {
                var list = (Current.SidebarModuleIds ?? Array.Empty<string>()).ToList();
                if (!list.Contains("usb-tool"))
                {
                    var at = list.IndexOf("tool-qrcode");
                    if (at >= 0) list.Insert(at + 1, "usb-tool");
                    else list.Add("usb-tool");

                    Current.SidebarModuleIds = list.ToArray();
                }
            }
            catch (Exception ex)
            {
                Log($"补侧边栏 U 盘工具模块失败: {ex.Message}");
            }

            Current.SidebarModulesRevision = 20;
            changed = true;
        }

        if (changed) Save();
    }

    
    
    
    
    
    private string? ReadTolerant()
    {
        if (!File.Exists(FilePath)) return null;

        using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    public void Save()
    {
        lock (SaveGate)
        {
            try
            {
            
            
                if (_loadFailed && !RecoverLoadFailedState())
                    return;

                Directory.CreateDirectory(Dir);

            
            
            
                var json = JsonSerializer.Serialize(Current, JsonOpts);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);

                if (File.Exists(FilePath))
                {
                
                    File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tmp, FilePath);
                }
            }
            catch (Exception ex)
            {
            
                Log("保存设置失败: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// 保护态（<see cref="_loadFailed"/>）下的一次保存前恢复（2027-01-02 审计 BUG-1）。
    ///
    /// <para>
    /// 以磁盘（或 .bak）内容为底，把「加载快照 → 当前 Current」的顶层属性改动重放上去；
    /// 不整份替换 Current —— 否则本次会话里改的设置、导入的配置会被旧磁盘内容静默冲掉。
    /// 主文件解析失败时也会再试 .bak，避免「主文件坏 + 当时 .bak 读不到」变成整个会话保存永久失效。
    /// </para>
    /// <para>
    /// 返回 false = 磁盘与备份都暂时读不到，跳过本次保存（保住唯一的好备份）。
    /// </para>
    /// </summary>
    private bool RecoverLoadFailedState()
    {
        string? existing;
        try
        {
            existing = ReadTolerant();
        }
        catch (Exception ex)
        {
            Log("设置文件仍然读不到，跳过本次保存: " + ex.Message);
            return false;
        }

        string? diskJson = null;
        if (existing is not null)
        {
            try
            {
                // 只验能否解析成 AppSettings（与 Load 同口径），不拿它替换 Current
                if (JsonSerializer.Deserialize<AppSettings>(existing, JsonOpts) is not null)
                    diskJson = existing;
            }
            catch (JsonException)
            {
                diskJson = null;
            }
        }

        if (diskJson is null)
        {
            var bak = TryRestoreFromBak(out var bakStatus);
            if (bak is not null)
            {
                diskJson = JsonSerializer.Serialize(bak, JsonOpts);
                Log("设置主文件不可用，以 .bak 备份为底合并本次改动");
            }
            else if (bakStatus == "ioerror")
            {
                Log("设置文件与备份暂时都读不到，跳过本次保存");
                return false;
            }
            // 主文件损坏且没有可用备份：没有可保护的内容，以当前内存为准重建
        }

        var baseline = string.IsNullOrEmpty(_loadBaselineJson) ? "{}" : _loadBaselineJson;
        var mergedJson = Core.SettingsMerge.Merge(baseline, JsonSerializer.Serialize(Current, JsonOpts), diskJson);
        Current = JsonSerializer.Deserialize<AppSettings>(mergedJson, JsonOpts) ?? Current;
        _loadFailed = false;
        _loadBaselineJson = "";

        // 保护态期间 Load 跳过的迁移，随这次保存补上（与 Load 尾部同序、同口径）
        EnsureNewSidebarModules();
        MigrateSidebarFooter();
        EnsureFeatureGates();
        SeedUpdateAutoPrefs();
        return true;
    }

    private void KeepCorruptCopy()
    {
        try
        {
            if (File.Exists(FilePath))
                File.Copy(FilePath, FilePath + ".bad", overwrite: true);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SettingsStore", "Services/SettingsStore.cs:1523", __ex); }
    }

    /// <summary>
    /// 从 .bak 备份恢复一份设置（主文件解析失败时用）。
    /// 不是深度校验：只要能被反序列化就收下 —— 有备份总比一堆默认值强。
    /// </summary>
    private AppSettings? TryRestoreFromBak(out string status)
    {
        status = "none";
        try
        {
            var bak = FilePath + ".bak";
            if (!File.Exists(bak)) return null;

            string json;
            try { json = File.ReadAllText(bak); }
            catch (Exception ex)
            {
                status = "ioerror";
                Log("从 .bak 恢复设置失败: " + ex.Message);
                return null;
            }

            if (string.IsNullOrWhiteSpace(json)) { status = "corrupt"; return null; }
            try
            {
                var result = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                status = result is null ? "corrupt" : "ok";
                return result;
            }
            catch (Exception ex)
            {
                status = "corrupt";
                Log(".bak 备份内容也无法解析: " + ex.Message);
                return null;
            }
        }
        catch (Exception ex)
        {
            status = "ioerror";
            Log("从 .bak 恢复设置失败: " + ex.Message);
            return null;
        }
    }

    private static void Log(string message)
    {
        try
        {
            Core.AppLog.Info("settings", message);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SettingsStore", "Services/SettingsStore.cs:1578", __ex); }
    }
}
