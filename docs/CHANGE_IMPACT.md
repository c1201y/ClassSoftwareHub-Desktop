# 变更影响清单

在[模块索引](MODULE_INDEX.md)搜索路径。先验证本行，再检查索引中引用本组的入口。改公共协议、共享数据或设置时逐一复测消费者。跨模块取并集。记录系统版本、操作、预期、实测和证据，缺设备标未验证。系统写入、真实安装与服务端联调仅用隔离环境和测试身份。

同一批改动运行一次[完整检查](START_HERE.md#本地检查)，再按命中的每一行做回归。最后一列是区分大小写的仓库相对路径正则，逗号表示任选，首个匹配决定归属。新增路径未覆盖时补规则。验收文字也会写入索引，修改表格后按[本地检查](START_HERE.md#本地检查)重新生成。

| 编号 | 功能 | 首查文件 | 必测场景与预期 | 匹配规则 |
|---|---|---|---|---|
| M01 | 查词与翻译 | Pages/DictionaryPage.xaml.cs | 双入口切模式，连续查词后关浮窗，核对历史和复制内容 | Dictionary,Lookup,DictEntry,Lexicon,Translation,Pronunciation |
| M02 | 日志与崩溃 | Services/LogReader.cs | 同一会话双窗过滤，追加和截断后核对行数，关闭后停止跟随 | AppLog,Log[A-Z],LocalLogs,LevelChip,CrashReporter,PerfLog |
| M03 | 投稿与预览 | Views/SubmitWindow.xaml.cs | 旧深链、命令行和软件页均打开向导，核对导出，测试预览图超限与伪造文件，测试端拒绝后保留草稿且不重复发送 | (?<!Feedback)Submit,Submission,OssUpload,PreviewImage |
| M04 | 软件与下载 | Pages/SoftwarePage.xaml.cs | 首次联网加载，取消后重试下载，换图只刷新受影响的 URL，核对详情与安装入口 | Software,(?<!Oobe)Download,Services/Package,ContentStore,ContentIcons,ContentInfo,ContentUpdater,NewlyAdded,DetailPage,AppCategory,StoreLink |
| M05 | 公告与首页 | Pages/WelcomePage.xaml.cs | 两版首页分别断网重开，验证公告回退和卡片导航 | (?<!Oobe)WelcomePage,NoticeFeed,Data/Notice,EchoCave,QuickLink |
| M06 | 导航与搜索 | Pages/ShellPage.xaml.cs | 搜索和深链进入同一页，后退后选中项一致 | ShellPage,NavLayout,NavTransitions,SearchIndex,AppUri,Pinyin,StableRank,ShellConfig |
| M07 | 工具宿主 | Data/ToolDef.cs | 工具列表、深链、浮窗分别打开，隐藏项不入搜索，前瞻关闭走回退 | ToolDef,ToolCarrier,ToolHost,Pages/ToolsPage,SubjectTools,AppPicker,MainWindow.Web,WebView,ToolPalette |
| M08 | 侧栏与固定项 | Views/ToolSidebarWindow.Layout.cs | 双侧换边后重启，跨屏拖动中离页，核对固定项、快捷键与拖影清除 | (?<!Oobe)Sidebar,Pinned,Hotkey,InteractionRules,LongPress,Services/Overlay,Island,FlyoutChrome,FloatingButton |
| M09 | 抽号与名单 | Core/NumberDraw.cs | 整页与迷你抽号同范围，抽尽再重置，核对历史和名单 | PickNumber,NumberDraw,Roster,NumberStepper,SpinField |
| M10 | 时钟与计时 | Pages/Tools/TimerToolPage.xaml.cs | 秒表暂停恢复，整页与迷你倒数结束只响一次，核对全屏退出 | Timer,Clock,Stopwatch,TimePoint |
| M11 | 课堂喊话 | Pages/Tools/AnnouncePage.xaml.cs | 两个测试端验证配对、拒绝与撤销，重连无重复消息 | Announce,LanPeer,SavedPeer |
| M12 | 函数图像 | Pages/FunctionPlotPage.xaml.cs | 网页与原生兜底用同一函数，缩放后核对断点与坐标 | Function,ExpressionParser |
| M13 | 方程与数学 | Pages/Tools/EquationPage.xaml.cs | 可解、无解和非法表达式各试一次，核对公式渲染 | Equation,Linear,Math,Rational |
| M14 | 化学配平 | Pages/Tools/ChemistryPage.xaml.cs | 核对系数、非法元素提示和收藏重载 | Chemi,PeriodicTable,FormulaEditor |
| M15 | 哈希校验 | Pages/Tools/EncodingToolPage.xaml.cs | 同文件从右键和工具页进入，摘要一致，取消后可重选 | EncodingTool,HashCheck,FileHash |
| M16 | 取色与图标 | Pages/Tools/ImageColorToolPage.xaml.cs | 两个入口取同一图片，核对复制、透明像素和缓存刷新 | ImageColor,(?<!Tray)Icon,CursorGrid |
| M17 | 二维码与文件分享 | Pages/Tools/QrCodeToolPage.xaml.cs | 测试网传输后关窗，确认链接失效与资源释放 | Qr,Share/,Firewall |
| M18 | 查找与磁盘 | Pages/Tools/DiskMapPage.xaml.cs | 无权限目录可跳过，取消扫描后重开，核对容量单位 | Disk,FileSearch,Treemap,ByteDisplay |
| M19 | 文档库 | Pages/DocLibraryPage.xaml.cs | 打开本地样例，跟随链接再返回，重启检查阅读位置 | Docs/,DocArticle,DocLibrary,DocView,PageContextDoc |
| M20 | Markdown与演示 | Views/Markdown/MicaEditorWindow.xaml.cs | 从托盘与文件关联打开同一文档，验证保存、导出、演示、代码块、外链和相对图片 | Markdown,MicaEditor,MicaPresentation |
| M21 | AI顾问 | Pages/HubAiPage.xaml.cs | 取消后立即重发，切页核对消息顺序，拒绝未授权工具 | HubAi,AiTimeBudget,AiAction |
| M22 | 反馈 | Pages/FeedbackPage.xaml.cs | 两页选择附件后取消，测试端失败不丢输入 | Feedback,FeedbackForm |
| M23 | 设置与迁移 | Services/SettingsStore.cs | 老配置缺字段与非法值分别加载，保存两次，其他偏好不变 | (?<!Version)Settings,Migration,ConfigMigration,FeatureGate,Experimental |
| M24 | 首次引导 | Views/Oobe/OobeSession.cs | 新用户离线再联网，返回上一步不丢选择，完成后重开不重复 | Oobe,WelcomeWindow |
| M25 | 启动与托盘 | App.xaml.cs | 最小化启动再二次唤醒，关窗入托盘，右键带文件只打开一次 | ^App[.],^Program[.],^MainWindow(?![.]Updates),StartupRules,LaunchSplash,Tray,ShellNotify,Topmost,ShellLauncher,ShellTarget,ShellMenu,AppLinks |
| M26 | 升级与运行库 | Services/Updating/UpdateFlow.cs | 按[迁移指南](../BUILDING.md#瘦包优先与故障恢复)验证瘦包优先、历史包与混装保护、失败改用同版完整包、缺包提示、取消、过期标记与回滚重启 | MainWindow[.]Updates,Updating/,Rollback,Version,Changelog,BuildIdentity,Bootstrapper,DotNet |
| M27 | 代理与恢复 | Services/LocalProxy/NetworkRecovery.cs | 隔离机修改外部代理后恢复，保留第三方配置，验证证书清理重试 | LocalProxy,ProxyHelper,NetTest,NetDiagnostics |
| M28 | 设备身份与协议 | Shared/SharedHost.cs | 使用模拟端测试超时、身份失效、非法链接与脱敏日志 | Shared/,License/,LicenseDialog,AgeEncryption,ChaCha,Telemetry,Github,UrlGuard,HttpHead,NetAudit |
| M29 | U盘与弹窗 | Services/Usb/UsbDeviceService.cs | 插拔测试盘、占用退出和多屏切换，确认监视器与动画释放 | Usb |
| M30 | PPT触控 | Pages/PptTouchPage.xaml.cs | 放映切页再退出，核对触控菜单、指针和键盘状态恢复 | Ppt,TeachingActions,VirtualKeyboard |
| M31 | 截图与贴图 | Views/SnipOverlayWindow.xaml.cs | 双屏不同缩放下框选，取消再截图，核对贴图坐标和保存路径 | Snip,ScreenCapture,ScrollCapture,ShotSaver,Sticker,Ocr,FreeView |
| M32 | 声音与亮度 | Views/VolumeWindow.xaml.cs | 更换默认音频设备与显示器，核对混音、静音和亮度同步 | Audio/,Volume,Brightness,DisplayCapabilities |
| M33 | 自动关机 | Pages/AutoShutdownPage.xaml.cs | 测试副本设定未来时刻并取消，重开后无残留计划 | AutoShutdown |
| M34 | 进程与白板守护 | Pages/ProcessGuardPage.xaml.cs | 隔离测试进程验证启停和例外，退出后不再监听 | ProcessGuard,EasiNoteGuard |
| M35 | 系统功能与优化 | Pages/SystemFeaturesPage.xaml.cs | 快照机检查拒绝提权、写后重读、还原和重启提示 | SystemFeature,SysFeature,Tweak,PageFile,ElevationGuard |
| M36 | 诊断与修复 | Pages/SystemRepairPage.xaml.cs | 只读扫描后取消，隔离机复查修复与启动项原值恢复 | SystemRepair,StoreRepair,Machine,Diagnostics/,SystemInfo,StartupItems,StartupPage |
| M37 | 卸载与清理 | Pages/UninstallPage.xaml.cs | 测试样本预览、隔离与恢复，确认非目标目录不受影响 | Uninstall,InstalledApp,Leftover,AppData,GhostFile,Quarantine,LegacyCleanup,CacheHome,Footprint,IndirectString |
| M38 | 主题与窗口 | Services/ThemeHost.cs | 主窗和外窗分别换主题，切换缩放，键盘焦点和滚动正常 | Theme,Backdrop,Mica,WindowHandle,WindowChrome,ModernWindow,Animation,Responsive,TextFit,Wheel,PressBounce,ButtonFeel,ChipLook,MessageDialog,Converters,FlyoutSlider,Palette/,Frosted,ImplicitOffset |
| M39 | 关于与法律 | Pages/AboutPage.xaml.cs | 查看许可、赞助和关于页，断网时本地文案可读 | About,Legal,Sponsor |
| M40 | 资源与内存 | Services/MemoryTrimmer.cs | 重开页面并清缓存，复查资源回载和后台内存趋势 | MemoryTrimmer,LruCache,EmbeddedAssets,UiText |
