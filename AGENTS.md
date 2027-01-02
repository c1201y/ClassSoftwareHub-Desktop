# ClassSoftwareHub 桌面端开发约定

Windows 桌面应用，主项目使用 WinUI 3 和 .NET 10，启动壳单独使用 .NET Framework 4.8。以下约定适用于本仓库。先定位本次任务，再按需查阅专项文档。

## 开始与交付

1. 在仓库根目录运行 `git status --short`、`git diff --stat` 和 `git diff --cached --stat`。保留已有修改、未跟踪文件和部分暂存状态。不要重置工作区或提交无关文件。
2. 用一句话写明复现操作、当前结果和预期结果。按[任务导航](docs/START_HERE.md)找到[模块编号](docs/MODULE_INDEX.md)，在[变更影响清单](docs/CHANGE_IMPACT.md)查同一编号。跨模块合并必测项。搜索类名、事件、设置键、工具 Id 和深链，核对第二入口。
3. 修缺陷先保留失败样例。只改实现该行为需要的文件。新增功能从[模板](templates/README.md)开始，边界及例外见[架构指南](docs/ARCHITECTURE.md)。不要顺带更换框架、重排界面或修改版本号。
4. 在 Windows 上用 PowerShell 7 先运行 `./tools/verify-refactor.ps1 -ArchitectureOnly`。交付代码前按[本地检查](docs/START_HERE.md#本地检查)完成完整检查和关联回归。不得为通过检查删断言、扩大豁免或批量刷新基线。
5. 源码审计的文件行数、空 catch 与禁止方向显式 using 按既有基线限制增量，不扩大额度；复杂度与 XAML 文案仅报告，逐项人工确认。交接写清变更、验证结果、未测场景和回退方式。仅在任务明确要求时发布、部署、同步其他仓库或操作真实用户数据。历史交接稿不代表当前任务。

下文保留源码注释引用的旧章节号。旧版 `AGENTS.OLD.md` 仅供追溯，不覆盖现行规则；经核实的细则见 [UI 与文案](docs/UI_GUIDE.md)、[版本及发版](docs/发版与版本规范.md)、[开发检查与技术债冻结](docs/DEVELOPMENT_GUARDS.md)。

## 1. 界面与入口

- **§1.0 页面**　优先用 WinUI 原生控件和默认焦点、键盘、悬停、禁用状态。设置行用 `SettingsCard` / `SettingsExpander`，结果用 `InfoBar`。禁用设 `IsEnabled`。保留首页、软件下载展示卡及投稿预览列表的定制行为。
- **§1.1 布局**　参照 [AutoShutdownPage](Pages/AutoShutdownPage.xaml)。内部 Grid 留白，三列 `24/*/24`，中列最大宽 960，不强设居中。底部自滚内容留 24，其余留 44。避免用 ScrollViewer 的 Padding 代替滚动范围。
- **§1.2 卡片**　复用 [App.xaml](App.xaml) 的 `CshCardStyle`（内容）和 `CshNavCardStyle`（入口）。保留既有圆角、间距和主题资源。
- **§1.2.1 / §1.3 图标**　按钮默认纯文字，主操作不加图标。并列命令或重复标签占位时才配图标，同屏最多三组。保留提示和无障碍名称。使用 E7、E8、E9 段字形并检查 Win10。长 Description 套可换行 TextBlock。
- **§1.2.2 原生与例外**　以 UI 指南的原生控件、样式和例外表为准。主标题栏用 WinUI TitleBar，保留 SyncSelectionFromFrame；一个确认弹窗只执行一个明确动作，即时保存的编辑弹窗用“关闭”。
- **§1.4 导航**　工具注册在 [ToolCatalog](Data/ToolDef.cs)，位置由 [NavLayout](Data/NavLayout.cs) 管理。窗口工具走 WindowType 分支，检查深链返回后的选中项。保留 Hub AI 常驻、Frame 缓存 2 和现有导航分组，不恢复旧角标。侧栏新增模块还要核对旧配置迁移。

## 2. 交互与文案

- **§2.2 用户文案**　用书面语说明操作和后果，避免第二人称、内部术语和重复解释。页头默认无副标题，工具副标题最多 25 字，卡片说明最多 20 字。正文不加粗，保留已指定的特殊文案，例如回声洞入口。
- 页面沿用导航栏返回，输入框操作放右侧。对话框提供“关闭”。永久删除和系统改动显示不可关闭的醒目警示。保留原始路径、查询词和错误文本，日志另行脱敏。用户界面避免感叹号、第二人称、开发者自白及重复标题；明确风险与用户原文优先。
- README 面向使用者。功能描述核对工具定义和实际入口。开发流程放在开发文档，发布说明按[更新模板](docs/更新文档模板.md)撰写。

## 3. XAML 与窗口

- 遇到 WMC9999，先检查 ComboBox.ItemTemplate 内的 x:Bind、跨文件 Page.Resources 的 BasedOn，以及模板内重名的 x:Name 和绑定路径。复杂选项可在代码中构造。避免在 SettingsExpander.Items 中嵌套 ItemsRepeater 数据模板。
- ContentDialog 显式指定所属 XamlRoot 和实际主题。隐式样式基于 DefaultContentDialogStyle。只给 ToolPaletteWindow 和 ToolSidebarWindow 使用独立外部主题。跨窗口用 ThemeBrush 和 ThemeHost，Mica 使用 Base，避免在 ActualThemeChanged 中同步替换背景材质。
- XAML 对象在 UI 线程创建。计时器保存为字段。页面离开或窗口关闭时停止计时、取消任务、解绑并释放 WebView2。异步回填确认目标仍有效，连续请求只显示最新结果。

## 6. 数据、启动与兼容

- 新纯规则放 Core，禁止引入 UI、Services 和直接 IO；文件、网络和设备操作放 Services，服务不新依赖具体页面或窗口。已有跨层适配是明示例外，不推广。页面负责交互。共享协议遵守 [Shared 约定](Shared/README.md)，查所有链接源码的项目，禁止新引入 WinUI 依赖。
- 保留已发布设置键、类型和默认语义。缺字段、未知值、非法值和重复加载分别测试。迁移编号只增不复用。读取首启状态早于 Settings.Load，保留 OobeState 的缺失、Pending、Done 三态。
- 软件清单首次联网获取，禁止塞进安装包。保留 ContentStore.Changed 刷新。关窗默认入托盘，二次启动应唤回原窗口。启动首屏不等待网络，切页不触发强制回收。

## 7. 系统操作和数据保护

- 系统变更完成后重读实际状态。区分用户取消、部分完成和失败。禁用启动项保留原值与文件，按状态最低位判断。关闭普通窗口优先 WM_CLOSE。写 HKLM 复用提权重入与结构化参数，系统修复不开放任意命令输入。
- 清理功能先读各服务的路径限制，区分只读检查、允许清理和禁碰范围。不得递归清空安装目录、删除未知备份或把禁碰项列为可选。测试用临时副本或隔离机。
- AI 只读，ToolRunner 白名单之外一律拒绝。采集只提供事实。用户输入不能作为代码执行。密钥仅使用已授权的配置来源，不从会话、历史日志或个人目录搜集，不写进代码、输出或提交。保存后清空输入框。公告日志不含正文。

## 10. 构建与更新

- **§10.1** 按 [BUILDING.md](BUILDING.md) 构建，并核对[版本与发版](docs/发版与版本规范.md)；已发布标签和安装资产不覆盖，同一通道递增版本，正式签名仅用授权环境。依据实际输出定位程序。保留通过 explorer.exe 交给桌面外壳重启的路径。构建签名与安装包签名分开核实。
- 保留符合条件时瘦包优先、完整包兜底。迁移、历史版本、本地包与待装包都要验证。安装器及选包变动按 M26 做回归，不能跳过来源或文件校验。

## 13. 前瞻功能

[FeatureGateCatalog](Services/FeatureGate.cs) 管理开关，入口只分流一次。新旧实现各自管理状态，分别验证开启、关闭、重启、旧配置。转正时先固定入口，再移除开关键并核对迁移。单删开关键可能让新实现永久不可达。
