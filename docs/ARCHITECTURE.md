# 架构与跨模块维护

先按[模块索引](MODULE_INDEX.md)找到文件，再用本文判断规则放在哪一层。具体回归项目见[影响清单](CHANGE_IMPACT.md)。M 编号是检索线索，跨模块调用还要搜索代码。

## 职责边界

<table class="mica-table"><tbody><tr><th>改动</th><th>归属与例子</th><th>边界</th></tr><tr><td>解析、筛选、校验、排序</td><td>Core，例如 LookupRules</td><td>显式传入输入和时间。新规则不读窗口、磁盘或全局设置。离线测试链接产品源码</td></tr><tr><td>网络、文件、设备</td><td>Services，例如 LogReader</td><td>服务持有资源，区分取消、部分完成和失败。画刷和控件留在界面层</td></tr><tr><td>跨客户端协议</td><td>Shared</td><td>核对所有项目的 Compile Include 和目标框架。AnnounceService 的既有界面依赖是特例</td></tr><tr><td>交互与生命周期</td><td>Pages、Views、Controls</td><td>页面持有选择、焦点、计时与订阅。共享算法与窗口独有的显示差异分开</td></tr><tr><td>偏好与升级</td><td>SettingsStore、FeatureGate</td><td>读取旧样例、保存、再次加载，比较其他偏好。前瞻开关分别测开和关</td></tr></tbody></table>

## 可执行的依赖边界

- 新的 Core 纯规则只依赖 BCL 的确定性计算、数据结构、显式输入与时间；不直接读取文件、网络、注册表或窗口，不新引 Services/Pages/Views/Controls 或 WinUI。当前 Core/AppLog、ContentStore、ClockSettings、WindowChrome 等历史文件同时承载基础设施或平台适配，这是现状而不是新设计范本。逐项迁移时保持入口，避免强制搬文件或改变行为。
- Services 拥有 IO/设备/网络状态和取消、资源释放、错误分类；新服务不调用具体页面/窗口。需要 UI 时由页面传入数据/回调，或沿 SharedHost/既有专用服务适配；历史 ThemeHost、设备提示等例外按现有入口维护，不扩展直接依赖。页面/窗口负责交互、导航、渲染与生命周期，不复制业务规则；Core 的新依赖由调用者显式输入。
- Shared 的冻结 API、C# 10/net6 交集、UI 特例照 Shared/README.md；启动壳链接的源还要编译 net48，不可把桌面版新 BCL 无条件放进去。修改公共协议前必须核对两个目标和真实/模拟端兼容。
- 工具层语法扫描的治理基线限制新增禁向显式 using、文件长度、空 catch 数量（见[开发检查](DEVELOPMENT_GUARDS.md)）。这不是完整语义依赖图，隐式引用、完全限定名、条件编译、数据绑定仍需审查；不应以通过基线当作绕开职责边界的许可。

## 启动与更新

- **M24、M25**　从 [App](../App.xaml.cs) 和 [StartupRules](../Core/StartupRules.cs) 追踪首启、主窗隐藏、启动画面和二次唤醒。最小化与启动画面是不同条件。OOBE 会话见 [OobeSession](../Views/Oobe/OobeSession.cs)。用旧配置、新装、未完成引导和右键带文件分别验证。
- **M26**　[InstallLayout](../Shared/Updating/InstallLayout.cs) 判形态，[SlimPackageGate](../Shared/Updating/SlimPackageGate.cs) 查运行库，[UpdateSelection](../Shared/Updating/UpdateSelection.cs) 采样，[UpdateCandidatePicker](../Shared/Updating/UpdateCandidatePicker.cs) 筛选并排序。检查历史版本、同版重试和不同架构时从这里开始。
- **M26**　[UpdateResume](../Services/Updating/UpdateResume.cs) 决定待装恢复，[UpdateFlow](../Services/Updating/UpdateFlow.cs) 在退出前复核、记录并调起安装器。[UpdateService](../Shared/Updating/UpdateService.cs) 消费本次结果，[RollbackCache](../Shared/Updating/RollbackCache.cs) 保留尝试与回退信息。[启动壳](../Bootstrapper/Program.cs) 还会处理启动失败。预读不应消耗重启标记。迁移能力、备份与恢复步骤见[构建指南](../BUILDING.md)。
- **M27**　[网络恢复](../Services/LocalProxy/NetworkRecovery.cs) 先确认 hosts，刷新 DNS 成功才删记录。证书由代理服务单独清理。PAC 前后重读。外部软件修改代理或用户拒绝时，保留恢复依据。

## 投稿与内容

**M03 软件投稿**　旧深链、搜索和软件页都应进入 [SubmitWindow](../Views/SubmitWindow.xaml.cs)。步骤通过草稿交换数据，避免跨页读取控件。关闭保存草稿，成功留在结果页。字段从 [SubmitDraft.BuildPayload](../Views/Submit/SubmitDraft.cs) 发出，在 [SoftwareApp](../Data/SoftwareApp.cs) 读回。新增字段还要与站点投稿接口和站点读取白名单核对。测试用例要经过写入、读取和显示，单测请求成功不足以证明字段保留。

- [SubmissionRules](../Core/SubmissionRules.cs) 负责下载项、校验值和导出。[SubmissionTransport](../Services/SubmissionTransport.cs) 处理请求入口。模拟超时不能证明服务端尚未入库，避免自动重复投稿。
- [PreviewImageProbe](../Shared/Net/PreviewImageProbe.cs) 检查扩展名、文件头、大小与像素。按常量构造上限及超限样本，另测第六张和伪造扩展名。[OssUpload](../Shared/Net/OssUpload.cs) 使用 preview 用途。草稿保存 `/api/preview?k=…` 规范地址，禁止保存临时签名和对象存储直链。服务端仍需独立校验。

**M04、M16 软件图标**　[GithubContentSync](../Shared/Net/GithubContentSync.cs) 按变更 URL 调用 [AppIconCache.MarkStale](../Services/AppIconCache.cs)，[ContentIcons](../Services/ContentIcons.cs) 处理复用与刷新。命中缓存仍需检查 stale。改图测试同时保留另一张未变化图标，验证离线、重连、快速滚动和切页返回。不为一张图重建整个 GridView。大图按目标尺寸解码，XAML 图像对象在 UI 线程创建。

**M05 首页公告**　[NoticeFeed](../Shared/Net/NoticeFeed.cs) 负责拉取和缓存，[Notice](../Data/Notice.cs) 解析。核对公告文件名、版本、有效期和两版首页。公告只读，不新增已读回传，不记录正文。沿用 Title、Message、ActionButton 和到期下架行为。

## 容易漏测的第二入口

<table class="mica-table"><tbody><tr><th>模块</th><th>规则与入口</th><th>特别容易漏掉的行为</th></tr><tr><td>M01 查词</td><td>LookupRules、查词页、快捷浮窗</td><td>空输入不发请求，快速切词不显示过期结果。旧历史缺时间、大小写重复时检查顺序</td></tr><tr><td>M02 日志</td><td>LogReader.TryAppend、LogListBehavior</td><td>页面和详情窗保留各自截断阈值。追加、文件截断、重开、跟随、主题和导出均检查</td></tr><tr><td>M12 函数</td><td>函数图像页 与网页资源</td><td>无 WebView2 时保留原生兜底。表达式不可当代码执行</td></tr><tr><td>M18 磁盘</td><td>DiskUsage</td><td>扫描生成目录树，进入子目录复用结果，取消与拒绝访问不能卡住界面</td></tr><tr><td>M19 文章</td><td>DocBlock、解析、显示、文本读取</td><td>同时检查页面与 AI 读取。正文中的竖线不应误判为表格。调整路由时同步核对文章来源中的应用内链接</td></tr><tr><td>M20 编辑</td><td>MicaEditorWindow、编辑、导出、演示</td><td>工具、托盘和文件关联共用窗口。验证保存、相对图片、导出后关闭、演示退出恢复焦点。保留第三方许可</td></tr><tr><td>M21 AI</td><td>ChatSession、ToolRunner</td><td>旧会话经 EnsureTree 补齐结构，续聊挂 CurrentId，重发保留父节点。取消后每个 tool<span data-mica-raw-punctuation="true">_</span>call 也要有对应响应。模型输出不能授予权限</td></tr><tr><td>M29、M31 浮窗</td><td>U 盘到达、截图和贴图</td><td>拔出、跨屏、动画中关闭、焦点恢复与硬件操作需实机验证</td></tr></tbody></table>

## 侧栏与多屏

1. **注册**　在 [SidebarModules.All](../Data/SidebarModule.cs) 确认稳定 Id 和 Kind。按已有 Palette、Page、Window、Action、Panel 分派。检查 SettingsStore 的 EnsureNewSidebarModules，迁移追加新编号，保留用户排序和隐藏选择。
2. **定位**　[ToolSidebarWindow](../Views/ToolSidebarWindow.xaml.cs) 按边管理多个实例。[Layout](../Views/ToolSidebarWindow.Layout.cs) 处理工作区与 DPI，[SidebarGeometry](../Core/SidebarGeometry.cs) 接收物理像素，[Drag](../Views/ToolSidebarWindow.Drag.cs) 保存换边后的新轴比例。改变方向时调整布局，避免搬动控件丢失滚动和焦点。快捷应用图标走 [AppIconService](../Services/AppIconService.cs)。
3. **交互**　菜单弹出时抑制自动收起，关闭时恢复。旧动画不能覆盖新状态。讲台动作结束再还原焦点，确认框尚未完成时保留焦点。区分真实边条拖动和[布局页拖动](../Pages/SidebarLibraryPage.Drag.cs)，分别验证鼠标、触摸长按、滚动和离页取消。
4. **验收**　M08 与 M23 一起测。左右两侧同时显示，跨不同缩放和负坐标屏幕拖动，换边后重启，拔插显示器。性能对比使用同机相同操作，日志条数不能替代响应时间。

## 扩展设计约束

涉及插件或外部教学系统时，先在模拟端验证协议版本、稳定标识、所需权限、启停与释放。未知操作、冲突标识和未授权能力默认拒绝。宿主在执行前检查参数，进程内接口不能隔离不受信任的代码。外部事件按标识去重，测试超时、乱序、断线和重连后的状态同步。关闭联动后，本地课堂工具仍可使用。
