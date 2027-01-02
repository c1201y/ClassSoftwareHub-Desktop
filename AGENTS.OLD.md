# AGENTS.md —— 改这个仓库之前必须先知道的

> 本仓库的硬约束收敛版：只写「必须遵守什么、违反会怎样」。
> 细则与踩坑史见 `.workbuddy/memory/PITFALLS.md`、`.workbuddy/memory/YYYY-MM-DD.md` 与 `docs/`。
> 2026-12-05 精简：删去论证过程与历史叙述，规则、路径、参数一字未改；需要取证用 `git show <提交>:AGENTS.md`。

---

## 接手入口

先按[任务导航](docs/START_HERE.md)定位[模块索引](docs/MODULE_INDEX.md)和[变更影响清单](docs/CHANGE_IMPACT.md)。新增功能从[模板](templates/README.md)开始。新克隆运行 ./tools/enable-hooks.ps1 启用暂存区检查。

先读 [架构与验收指南](docs/ARCHITECTURE.md)，确认已有工作区改动和第二个调用入口。每批只改一个行为，保留旧配置、已修复路径和界面差异。查词共用 LookupRules，日志共用 LogBrowser 和 LogReader。投稿、侧栏、启动、更新、网络恢复的唯一规则入口见指南的维护表。新增纯规则不得依赖窗口。

在仓库根目录运行 `.\tools\verify-refactor.ps1 -ArchitectureOnly` 做快速检查，交接前运行 `.\tools\verify-refactor.ps1 -LocalOutput`。记录未做的真机验收和本批回退点。后文各项约束继续适用。

## 0. 三十秒了解这个工程

<table class="mica-table"><tbody><tr><th>项</th><th>值</th></tr><tr><td>类型</td><td>WinUI 3 桌面应用（单 exe，无后端）</td></tr><tr><td>目标框架</td><td>net10.0-windows10.0.26100.0，最低支持 10.0.17763（Win10 1809）</td></tr><tr><td>规模</td><td>以当前工作区为准，统计产品代码时排除工具、测试和生成物</td></tr><tr><td>定位</td><td>教室 / 机房：软件下载、课堂工具、系统维护、AI 只读顾问</td></tr></tbody></table>

**两条架构前提，不可动：**

1. 安装包**不自带内容**（2026-10-05 定）⇒ 软件清单只能联网取，新机首启必须联网；`ContentStore.Changed` 负责数据到位后刷新界面，⛔ 不能删。
2. 关窗默认**收进托盘**（`CloseToTray`）⇒ 再点图标必须靠命名事件唤回主窗口，⛔ 不能像早期那样 `Environment.Exit(0)`。

---

## 1. 界面：能用 WinUI 3 原生，就不要自己造

> 2026-10-31 定：「无论是视觉效果还是组件使用，能使用 WinUI 3 原生，包括控件、卡片、页面排版等一切内容，除非我特殊设定。」

<table class="mica-table"><tbody><tr><th>层面</th><th>用原生</th><th>⛔ 不要</th></tr><tr><td>控件</td><td>SettingsCard / SettingsExpander / InfoBar / ListView / GridView / ComboBox / ToggleSwitch</td><td>用 Border + StackPanel + ToggleSwitch 拼「看着像设置行」的东西</td></tr><tr><td>卡片</td><td>页面布局卡：SettingsCard / CshCardStyle / CshNavCardStyle</td><td>自定圆角、阴影、描边（展示型入口卡除外）</td></tr><tr><td>图标</td><td>FontIcon（E7 / E8 / E9 段）、SymbolIcon</td><td>拿字形码画箭头、手绘 Ellipse 当状态点</td></tr><tr><td>状态</td><td>IsEnabled = false 进 Disabled 视觉；结果用 InfoBar</td><td>用 Opacity 自造灰阶、自画成功 / 失败圆点</td></tr><tr><td>排版</td><td>§1.1 母版骨架 + App.xaml 全局样式</td><td>自创栏宽、自定 Margin 体系、另起圆角与间距</td></tr><tr><td>交互</td><td>控件自带的悬停 / 按下 / 焦点框 / 展开动画 / 键盘导航</td><td>覆盖 ControlTemplate 只为调手感</td></tr></tbody></table>

**判定标准**：看不出哪一处是应用自己画的，就算合格（例外只有本节末尾清单里的实例）。

**卡片有两类，别一刀切**（2026-10-31）：

<table class="mica-table"><tbody><tr><th>类型</th><th>位置</th><th>口径</th></tr><tr><td>页面布局卡（内容卡、设置行、可折叠区）</td><td>其余所有页面</td><td>WinUI 原生：SettingsCard / CshCardStyle / CshNavCardStyle，圆角与留白不改</td></tr><tr><td>展示型入口卡</td><td>首页 Pages/WelcomePage.xaml、软件下载 Pages/SoftwarePage.xaml</td><td>指定自定视觉，照现有实现维护，⛔ 不要「顺手改成原生」</td></tr></tbody></table>

展示型入口卡仍有边界：颜色 / 描边取 `ThemeResource` / `ThemeBrush`，⛔ 不硬编码色值；圆角只用现有档位（卡内底板 6 / 10、卡片本体 8、首页大容器 12）；悬停沿用两页现有 `Card_PointerEntered` / `Card_PointerExited`。

**已确认的偏离实例**（照现有实现维护，⛔ 不推广、⛔ 不「顺手改回原生」）：

<table class="mica-table"><tbody><tr><th>位置</th><th>偏离写法</th><th>依据</th></tr><tr><td>首页快速开始、软件下载软件卡</td><td>自定卡片视觉，不套 CshCardStyle / CshNavCardStyle</td><td>2026-10-31</td></tr><tr><td>投稿向导预览图列表（Views/Submit/Steps/SubmitExtraPage.xaml.cs 的 RefreshPreviewList()）</td><td>StackPanel + 逐项 Border 手拼；Padding 8、CornerRadius 6、BorderThickness 1、描边 CardStrokeColorDefaultBrush；不用 ListView</td><td>2026-12-05 定</td></tr><tr><td>Markdown 新版编辑器 Views/Markdown/TypedownWindow、工作台 MarkdownStudioWindow</td><td>编辑区分别是网页编辑器 / 原生 TextBox，预览都用 WebView2 承载网页；外壳 / 命令栏 / 菜单 / 文件对话框仍原生</td><td>2026-12-05 定</td></tr></tbody></table>

预览图列表是「最多 5 项、结构固定、不可选、不滚动」的短列表行，不是卡片也不是设置行。边界：只许拼这种短列表行；⛔ 不许同页造成第二套行样式，那个 6 不推广为新档位；行内只用原生控件（`TextBlock` / `Image` / `Button`），⛔ 不自绘形状。描边画刷现为直接索引 `CardStrokeColorDefaultBrush`，是否改 `ThemeBrush.Get` 未定，动到时单独确认。

### 1.1 页面骨架（母版 `Pages/AutoShutdownPage.xaml`）

```xml
<ScrollViewer VerticalScrollBarVisibility="Auto">
    <Grid Margin="24,36,24,44">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="24" />
            <ColumnDefinition Width="*" />
            <ColumnDefinition Width="24" />
        </Grid.ColumnDefinitions>
        <StackPanel Grid.Column="1" MaxWidth="960" Spacing="4">
            <StackPanel Spacing="6" Margin="0,0,0,20">
                <TextBlock Text="页面标题" FontSize="28" FontWeight="Bold" />
                <TextBlock FontSize="12" Opacity="0.65" TextWrapping="Wrap" Text="一句话说明。" />
            </StackPanel>
            <Border Style="{StaticResource CshCardStyle}">…</Border>
        </StackPanel>
    </Grid>
</ScrollViewer>
```

- 37 个页面里 25 个 `MaxWidth="960"`、23 个用三列 `24/*/24`，这是既成标准。开新页照参照页逐字抄，⛔ 别自己推。
- `MaxWidth` 写在中间列，⛔ 不加 `HorizontalAlignment="Center"`（会让 Grid 缩到内容宽度再居中），⛔ 不写 `Right`。
- 底部间距分两种：内容列末行是自滚容器写 **24**，非自滚元素写 **44**。
- 间距写内部 `Grid.Margin`，⛔ 不写 `ScrollViewer.Padding`（底部 padding 不参与滚动范围，末条会被裁）。

### 1.2 卡片只认两种样式（`App.xaml`）

<table class="mica-table"><tbody><tr><th>样式</th><th>圆角</th><th>用途</th><th>Padding</th></tr><tr><td>CshCardStyle</td><td>4</td><td>内容卡（说明、表单、结果）</td><td>16,12</td></tr><tr><td>CshNavCardStyle</td><td>8</td><td>入口 / 导航卡</td><td>14,18</td></tr></tbody></table>

⛔ 内容卡圆角必须 4 不是 8：4 是系统 `ControlCornerRadius`（原生 SettingsCard / Button / ComboBox 都是 4），8 是浮层 `OverlayCornerRadius`。手写卡片用 8，摆在原生控件旁边一眼看出「两个来源」。

例外只有两处：展示型入口卡不套这两套样式；投稿向导预览图列表是短列表行，圆角 6 + 1px 描边为既定实例。除此一律回到本节两套样式。

### 1.2.1 图标与按钮：默认纯文字（2026-11-21 定）

- 配图标只有两种场合：命令栏里的并列操作（`AppBarButton`，必须留 `ToolTipService.ToolTip` 与 `AutomationProperties.Name`）、同一组按钮文字重复到占地方。
- 同屏配图标的按钮**不超过 3 个**，`CommandBar` 内的命令按一组计。
- ⛔ 不给主操作（`AccentButtonStyle`）配图标；⛔ 不用图标替代文字。
- 字形只取 E7 / E8 / E9 段，且必须与按钮文字同义。

### 1.3 另外两处必翻车

- `SettingsCard.Description` 写字符串不会换行，长句必须套 `<TextBlock TextWrapping="Wrap"/>`，否则把卡片顶宽、挤出窗口。
- 字形码只用 E7 / E8 / E9 段；ED 段在 Win10 是空框。换图标前先渲图确认有字形、且不与其它项撞脸。

### 1.4 导航结构（`Pages/ShellPage.xaml`）

- 上半区：首页 / 软件下载 / Hub AI / 侧边布局 / 教室喊话 / 函数图像 / 课堂工具 / 系统工具 / 实验性功能（有子项时永远最后一位；catalog 为空则整组隐藏）。
- 可自定义位置的项由 `Data/NavLayout.cs` 摆位，⛔ 不在 XAML 写死。顺序：教室类在前、系统类在后，统一排在「课堂工具」之上；教室喊话固定在「电教指南库」之上；函数图像默认收在课堂工具分组内（2026-12-20）。
- 下半区：任务进行 / 关于 / 设置。「关于」收拢应用信息、反馈、更新日志、回声洞、授权、条款；`case "feedback"` / `case "changelog"` 保留。
- 工具子项由 `ToolCatalog.All` 动态生成，工具清单只有一份。
- 工具默认是页面。`ToolDef.WindowType` 非空表示「工具即窗口」，**不进导航与工具页**
  （`NavLayout.Tools` 把它滤掉），入口走侧边栏 / 托盘 / 右键；搜索命中或深链进入时由
  `NavigateTagCore` 的 WindowType 分支打开窗口并恢复原选中项。目前只有 Markdown 工具走这条，
  指向工作台 `MarkdownStudioWindow`；旧工具页与旧写作窗已无入口。
- `Frame.CacheSize = 2`（0 会切页顿、12 会攒页面，都被否过）。
- Hub AI 永远常驻，不受总闸控制。

### 1.5 角标与实验性功能（2026-11-20 全部撤下）

- 导航项 New / Beta 角标已整套移除（`NavBadges`、`BadgesAreFresh`、`ComposeLabel`、`MakeTextBadge`）；存档字段 `BadgeSinceVersion` / `BadgeSinceUtc` 保留不用。
- `Controls/ExperimentalBadge` 与各页 `<ui:ExperimentalBadge FeatureId="…" />` 保留，`Update()` 恒 `Collapsed`；恢复标记就改回按 `ExperimentalFeatureCatalog.Find` 判断。
- 「实验性功能」分组仍在 XAML 与路由里，但 **2026-12-13 起 catalog 为空**：唯一一项「程序专杀」已转正、从 `ExperimentalFeatureCatalog` 移除并加进 `ToolCatalog`（`Group = System`），导航自动挂到「系统工具」下。`BuildExperimentalNavItems` 在 catalog 为空时把分组 `Collapsed`，catalog 非空会自动恢复；`SearchIndex` 里 tag `experimental` 的条目也随分组一并撤下，加回实验特性时要一起补。
- 口径：Beta = 已确定要做、还在打磨；实验性 = 连要不要做都没定，⛔ 不要混用。

### 1.6 侧边栏模块（`Data/SidebarModule.cs` 是唯一清单）

- 加模块只改一处：往 `SidebarModules.All` 加一条，导航与侧边布局页自动跟随。老存档由 `EnsureNewSidebarModules` 按 revision 补入，当前 **rev16**。
- Kind 五种：`Palette` / `Page` / `Window` / `Action` / `Panel`。⛔ 没有「开关型模块」：要做开关就做一个 `Action` 按钮，单击弹 `Flyout`、里面放原生 `ToggleSwitch`（照 `ToolSidebarWindow.ShowPptTouchFlyout` / `ShowSecurityFlyout`）。
- ⛔ 「某件事的开关」才做成菜单，别把几件事合成一项（2026-11-08 把五个入口合成「快捷入口」被否）。
- `MenuFlyoutItem` 装不下 `ToggleSwitch`：用 `Flyout` + `StackPanel`，并把 `ToggleSwitch` 的 `MinWidth = 0`、`OnContent` / `OffContent` 置空。
- 改 revision 前先问「谁已经跑过旧逻辑」：已记成旧号的存档救不回来，⛔ 一次改不到位就另加一个号，别指望重跑。
- 弹菜单期间必须 `SuppressAutoCollapse = true`，`Closed` 里恢复并补收一次（`CollapseAfterPopupsClosed`），否则菜单关了边条赖着不收。
- 快捷应用独立成栏（2026-11-22）：`AppSettings.SidebarPinnedPosition` = `left`（左列贯穿）/ `top`（工具上方两行内滚动）；贴上 / 下边固定「工具 / 快捷应用 / 操作按钮」三段。四种形态共用一块 `BodyArea`，坐标只在 `ApplyBodyLayout()` 切，⛔ 不搬控件（会丢滚动位置与焦点）。
- 只有「软件栏在左」时加宽（`SoftwareBarWidth = CellWidth + 1`）；横条厚度用 `FlatPlannedHeight()` 量出来，⛔ 不写死常量。
- 快捷应用图标走 `Services/AppIconService.Get()`，⛔ 别用 `StorageFile.GetThumbnailAsync`（`.lnk` 取不到，只剩通用字形）。

---

## 2. 交互与文案（最容易返工的几条）

<table class="mica-table"><tbody><tr><th>规约</th><th>说明</th></tr><tr><td>文案一律书面语</td><td>不出现口语、不出现「你」、不用「啥 / 搞定 / 一下」；按钮写「确认清理 / 暂不清理 / 关闭」，不写「知道了 / 不用了」</td></tr><tr><td>正文不用粗体</td><td>卡片与正文内 TextBlock 不加粗（UninstallPage.xaml:107）</td></tr><tr><td>返回只用导航栏那一个</td><td>页面内不另做返回按钮</td></tr><tr><td>永久删除类功能</td><td>常驻红色警示条，不给关（2026-10-15 定）</td></tr><tr><td>会改动系统的功能</td><td>同上，常驻提示、不给关</td></tr><tr><td>ContentDialog</td><td>至少一个关闭钮，文案写「关闭」</td></tr><tr><td>按钮贴输入框右侧</td><td>⛔ 不把按钮单独摆在控件下面</td></tr><tr><td>用户原始输入原样传</td><td>路径、报错原文、查询词一个字都不加（2026-10-15 定）</td></tr><tr><td>界面不写技术免责声明</td><td>⛔ 不解释「为什么没有某项功能」，不出现 UAC / SmartScreen / CLSID 这类词</td></tr></tbody></table>

### 2.1 给用户看服务，不给开发者看技术（2026-10-31 定）

- ⛔ 界面不写技术免责声明、不解释「为什么没有某项功能」，不用「影响面过大」「很难联想到是它改的」这种防御性说法。
- 取舍理由、Dism++ 哪些整类不抄、键路径为什么这么选 —— 写进代码注释（`Data/Tweaks/TweakCatalog.cs` 文件头有一份）或本文档，⛔ 不上界面。
- 真要提边界只留一句人话，不点名技术组件；能删就删。页面最该留的是操作说明（点了会发生什么）。

### 2.2 文案密度：一行能说清的不要用三段（2026-10-31 定）

<table class="mica-table"><tbody><tr><th>位置</th><th>上限</th><th>写法</th></tr><tr><td>页头副标题</td><td>默认不写；工具类页最多 25 字</td><td>只讲「这是什么工具」</td></tr><tr><td>卡片说明</td><td>20 字</td><td>讲后果，不讲原理</td></tr><tr><td>与标题重复的说明</td><td>整条删掉</td><td>—</td></tr><tr><td>页尾说明块</td><td>不写</td><td>需常驻警示改 InfoBar IsClosable="False"</td></tr><tr><td>开发者自白</td><td>严禁</td><td>开发过程不是用户信息</td></tr></tbody></table>

- 对标 Windows 11 设置页：页头无副标题，设置行说明 11–15 字。
- 标题也书面化：「消息检查间隔」不是「多久检查一次消息」；⛔ 不出现第二人称（你自己 / 您）。
- ⚠️ 亲手写定的文案不动，看见不合规先问一句是不是他定的（例：回声洞「请点击这里收看 ClassSoftwareHub 群友的逆天发言！」）。

### 2.3 README 与对外说明（2026-11-11 定）

- 骨架：居中图标 180×180、标题、副标题、徽章、定位说明、三条互链（网站 / 网页版源码 / Win7 版），`## 功能` 按组列「**加粗小标题**：一句说明」，再接 安装 / 系统要求 / 更新 / 反馈 / 其他内容。
- ⛔ 不写技术栈与开发流程，编译发版只在末尾留一行指向 `BUILDING.md`；徽章只放 Stars / Release / 许可证 / 系统版本。
- 功能条目照 `Data/ToolDef.cs` 的 `Desc` 与实际能力写，⛔ 凭印象编。

---

## 3. XAML 编译器：三种必崩组合（`WMC9999`，无行号）

1. `ComboBox.ItemTemplate` + `x:Bind` → 崩在 PageCodeGen，选项改在代码里手建。
2. `Page.Resources` 里跨文件 `BasedOn="{StaticResource …}"` → 崩在 Pass2，Setter 老实照抄。
3. 模板里 `x:Name` 与 `x:Bind` 路径同名 → 崩。

同源两条：

- `SettingsExpander.Items` 里塞 `ItemsRepeater` + `DataTemplate` → 进页面进程直接被杀死，无退出日志。
- `ContentDialog` 隐式样式必须 `BasedOn="{StaticResource DefaultContentDialogStyle}"`。
- ⛔ `ContentDialog` **不继承**页面根元素的 `RequestedTheme`（2026-12-05 实测：应用深色 + 系统浅色时，
  分享弹窗整块纯白）。每个 `new ContentDialog` 必须显式设
  `RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,`
  （Page 与 Window 都有 `Content`）；静态工具类用传入的 XamlRoot 取
  `(xamlRoot.Content as FrameworkElement)?.ActualTheme`。全库已按这条补过一轮，新写弹窗别再漏。

---

## 4. 线程与生命周期

- `DispatcherQueueTimer` 必须存成字段，局部变量被 GC 收走就再也不 tick。
- 创建 XAML 对象（`BitmapImage` / `WriteableBitmap` / `SvgImageSource`）必须在 UI 线程。
- `ActualThemeChanged` 里同步替换 `SystemBackdrop` → 崩（0xc0000005），材质那套已整体回滚，⛔ 别再碰。
- 后台任务要可取消；扫描一律后台线程 + 逐项回填。

---

## 5. 主题：两套，别搞混（`Services/ThemeHost.cs`）

<table class="mica-table"><tbody><tr><th>套</th><th>范围</th></tr><tr><td>应用主题（设置里的「主题」）</td><td>其余所有窗口：主界面、工具窗、浮窗、截图窗、条款窗、日志</td></tr><tr><td>外部组件主题（「桌面悬浮窗单独设置外观」）</td><td>仅 ToolPaletteWindow 与 ToolSidebarWindow</td></tr></tbody></table>

- 只有这两个窗口构造时传 `external: true`，其余一律不要。
- 取画刷用 `ThemeBrush.Get(…)`，⛔ 别用 `Application.Current.Resources[…]`（跨窗口取不到，认的是应用级主题）。
- Mica 用 `MicaKind.Base`（`BaseAlt` 深色下偏色发脏）。
- 不能等布局周期就要当前深浅色时，用 `ThemeHost.ThemeFor(external)`。

---

## 6. 存档与协议

- `SettingsStore` 的 revision 是迁移账本：新增侧边栏模块必须补号；作废编号保留不复用（3 号已跳号）。
- 会话是树不是数组：续聊挂 `session.CurrentId`，只有「编辑重发 / 重新生成」才用调用方 `parentId`。
- `assistant` 带 `tool_calls` 就必须有对应 `role=tool` 应答，少一条下次请求直接 400（点「停止」后再提问也撞）。
- 共用存档整份覆盖会抹掉另一边；存档格式必须能吃旧文件（`ChatSession.EnsureTree` 自动补 id / parentId）。
- 改存档 json 前先 `taskkill` 应用（退出时整份写盘会抹掉手改）。
- 「首次运行」只能靠 `settings.json` 是否存在判断，且必须在 `Settings.Load()` 之前取。OOBE 用三态 `OobeState`：无字段 = 老用户 / `Pending` = 新装未走完 / `Done`。⛔ 别改成 bool（老存档会被读成 false，升级一次弹一次）。
- OOBE 页面在 `Views/Oobe/`，`Views/WelcomeWindow` 只是壳（Frame + 底部导航）。步骤表在 `OobeSession`，取值在 `OobeDraft`，写盘只在 `ApplySettings` 一处。⛔ 别把页面逻辑写回窗口。⛔ 不加「跳过」（2026-10-31 定）。
- 调向导 `pwsh tools\oobe.ps1`：调试版走 `--oobe-preview`（不读写 `OobeState`、不改本机设置）；正式版路径是临时置 `Pending`、退出后原样还原 `settings.json`（备份在 `%TEMP%\ClassSoftwareHub-OobeReplay`，异常时下次启动询问是否还原，或 `-Restore`）。⛔ 两条路都要先结束运行中的实例（单实例 Mutex 会让第二个进程只唤醒旧窗口）。

### 6.1 文档库（`文档库/` 与 `Services/Docs/`）

- 文章目录 `文档库/<id>/`：`meta.json` + 正文（md / txt / docx / pdf），id 只允许小写字母、数字、横杠；按需从 GitHub 拉取后缓存本机，⛔ 不随站点发布。
- Markdown 支持：标题、列表（含任务）、引用、代码块、表格、分隔线、图片；行内粗体 / 斜体 / 删除线 / 行内代码 / 链接。
- ⛔ 改解析要同改四处：`Services/Docs/DocBlock.cs`、`MarkdownDocParser.cs`、`Controls/DocView.cs`、`DocReading.cs`（漏最后一处＝界面能看、AI 读不到，不报错）。
- ⛔ 表格必须先看下一行是不是 `|---|` 分隔行，否则正文里的 `A | B` 会被吞成表格。
- 投稿走 Issue 表单（`.github/workflows/doc-submission.yml` → 草稿 PR），`scripts/validate-docs.mjs` 是唯一拦截点，⛔ 别去掉。
- `文档库/in-app-links/article.md` 是应用内跳转标识清单（22 个页面 tag、18 个工具 id、9 组设置分组、全部文章 id）。加页面 / 加工具后必须回来同步。

### 6.2 软件清单：加字段要改四处

任何一处没加，字段就静默丢弃，不报错、日志里也没有：

<table class="mica-table"><tbody><tr><th>环节</th><th>位置</th></tr><tr><td>桌面提交</td><td>Views/Submit/SubmitDraft.cs 的 BuildPayload（唯一入口为投稿向导）</td></tr><tr><td>投稿接口</td><td>站点 submit-worker/worker.js 的 fileContent</td></tr><tr><td>站点读取</td><td>站点 src/gallery/data/index.ts 的 PICK</td></tr><tr><td>桌端读取</td><td>Data/SoftwareApp.cs</td></tr></tbody></table>

⚠️ worker 源码在仓库里只是备份，改完必须重新部署到 Cloudflare 才生效。接口 `/api/submit` 按 `SUBMISSION_META_KEYS` 重建草稿，字段名不在这张表里就不进草稿。

### 6.3 投稿向导（`Views/Submit/`，2026-11-12 重做，旧页冻结）

<table class="mica-table"><tbody><tr><th>步骤</th><th>页面</th><th>内容</th></tr><tr><td>1</td><td>SubmitStartPage</td><td>从 GitHub 读取（可选，读不到不影响继续）</td></tr><tr><td>2</td><td>SubmitInfoPage</td><td>名称、ID、图标、分类、简介、详细介绍、联系方式</td></tr><tr><td>3</td><td>SubmitPackagePage</td><td>适用系统、版本、体积、下载项</td></tr><tr><td>4</td><td>SubmitExtraPage</td><td>官网、仓库、开发者、协议、提示条、商店、排序、预览图（全选填）</td></tr><tr><td>5</td><td>SubmitReviewPage</td><td>摘要、缺失项定位、提交、兜底</td></tr></tbody></table>

- 三处 UI 入口（软件下载页、首页卡片、全站搜索）开窗口；旧提交页已删除，`csh://page/submit` 与 `--page=submit` 由 `NavigateTagCore` 的 `case "submit"` 直接打开投稿向导，⛔ 别把旧页加回来。
- ID 由名称自动生成（`Services/SoftwareSlug` + `Core/PinyinTable`，`Assets/Pinyin/pinyin.tsv` 内嵌）；撞车加 `-2`；手改过（`IdEdited`）不再跟随名称。
- 关窗即存草稿 `%LOCALAPPDATA%\ClassSoftwareHub\submit-draft-v2.json`（与旧页 `submit-draft.json` 分开）；联系方式只存密文，恢复后需重填。
- 页面之间不互相读控件：校验跟每一步走（`ISubmitStep.Validate`），缺失项在核对页可点击跳回。
- ⛔ 别抄 OOBE 语义：投稿可随时关窗、不写设置、成功后在结果页不自动关窗。

---

## 7. 系统操作：成败一律「重读状态」判定

- ⛔ 成败一律「改完再读一遍实际值」：`Process.Start(Verb=runas)` 会阻塞到点了 UAC，经 ShellExecute 拿不到可靠 `ExitCode`（`FirewallGateway` 吃过「日志写成功、规则没建」的亏）。
- 启动项「禁用」只写 12 字节状态位，不删值不动文件；判据是最低位奇数 = 禁用，⛔ 别写 `== 0x03`（0x06 会误判）。
- 「关窗口」一律 `WM_CLOSE` 优雅关闭，⛔ 不硬杀；做完把焦点还回去，但「要先问一句」的动作先不还。
- 系统修复页刻意不给命令输入框（那是「修一下」，不是终端）。
- 写 HKLM 优先「本程序提权重入」，⛔ 不拼 `reg.exe` 命令行：主进程写 JSON 清单 → `Process.Start(自身, "--xxx-admin 清单", Verb=runas)` → 子进程在 `App()` **最前面**接管（必须在 `InitializeComponent` / 单实例 / 主窗口之前，否则会去叫醒非提权实例，用户只看到窗口一闪）。照 `StartupItems` / `LeftoverCleaner` / `PageFileService` 抄。
- `REG_MULTI_SZ` 在命令行里的分隔符写法只能靠改完看结果验证，这是走提权重入的理由。

---

## 8. 安全边界（写进产品承诺，不许松）

- AI 只读：`ToolRunner.ExecuteAsync` 白名单即全部可执行动作，⛔ 里面不许有删除、修改、注册表写入、结束进程。
- 采集只放事实：`MachineSnapshot` / `MachineDigest` / `PageContextDoc` 只陈述不下结论。
- AppData 三层边界：只读体检 / 白名单清理 / 禁碰区；禁碰区一律不列出来（列出来就有人去勾）。
- 用户输入绝不当代码执行：`ExpressionParser` 没有 `eval`、没有 `DataTable.Compute`。
- 密钥不进日志，保存后立刻从界面清空；公告日志只记 id / 长度 / 有无署名，⛔ 不记正文。
- ⛔ 不留后门式入口：`CacheHome`、`InstallerCleanup`、`LogHome`、`LegacyCleanup` 各有一条安全边界注释，改之前先读。

---

## 9. 性能红线

- 首屏绝不联网：`UpdateNotice` 只存结果、不发起检查。
- 切页路径上不做内存回收：`MemoryTrimmer` 由 `IsIdle` 闸门控制，只在窗口不可见时回收。
- ⛔ 别给 `GridView` 换新的 `List` 当 `ItemsSource`（会重建全部容器与图标），用状态指纹跳过（`SoftwarePage`）。
- WebView2 生命周期自己管：渲染进程独立，`GC.Collect` / `EmptyWorkingSet` 碰不到它（激活页面约 100 MB）。`ToolHostPage` 控件由代码创建、离开即 `Close()`；「数学实验室」先降到 `MemoryUsageTargetLevel.Low`，`WebViewMemory.IdleCloseMs`（10 分钟）内没重入再关。⛔ 别把 `WebView2` 写死在 XAML 里（`Close()` 过的控件不能复用）。`TrySuspendAsync` 在本项目稳定失败，⛔ 别指望它。
- 磁盘空间只扫一次：`Services/DiskUsage.cs` 建整棵 `DiskNode` 树，下钻只渲染，⛔ 进目录再 `ScanAsync`。单节点上限 `MaxFilesPerNode = 2000`，超出并入 `TrimmedFileBytes/Count`。
- 大图标按 `DecodePixelHeight` 解码，⛔ 别整张全尺寸解。

---

## 10. 构建与发版

```bash
MSBUILDDISABLENODEREUSE=1 dotnet build ClassSoftwareHub.Desktop.csproj -c Debug
```

（`MSB4175` / `MSB6001` 来自常驻构建节点缓存的旧程序集，所以要禁节点复用。）

- `MSB3021` / `MSB3027` = exe 被运行中的实例锁住，不是代码错：先关应用。
- ⛔ 别用 `dotnet build -t:Compile` 判断 C# 对不对：它不生成 XAML，obj 一干净就满地 `CS0103 InitializeComponent` / `CS5001 没有 Main`。绕占用用完整构建 `-p:OutputPath=E:/ClassSoftwareHub-Verify/bin/`；换回默认路径前先删 `E:\ClassSoftwareHub 工作工具与产物\ClassSoftwareHub-Build\obj\ClassSoftwareHub.Desktop`。
- 官方包必须带构建签名（2026-11-04 起），缺了会静默降级成「要求输激活码」：`tools/build-stamp.mjs --version <版本>` → `-p:CshBuildStampB64=`；构建号 = 版本 + 提交短 SHA，⛔ 版本号先提交再签名。`CSH_BUILD_SECRET` 只在内存里，⛔ 不落盘、不回显。核验 `grep -a -c CshBuildStamp dist/app/ClassSoftwareHub.dll` > 0。
  本机找不到密钥时：从 `~/.workbuddy/projects/**/*.jsonl` 正则捞候选，用已发布包里的 `CshBuildStamp` 构建号反算 HMAC 比对，唯一命中即有效。
- 写 `.ps1` 必须恰好一个 UTF-8 BOM：`Write` 已自带，⛔ 别再用 `utf-8-sig` 写一遍（双 BOM 报「意外的属性 CmdletBinding」），去掉又会让中文按 GBK 解。写完用 `Parser::ParseFile` 验一遍。
- 构建产物不在仓库里：`Directory.Build.props` 把 `BaseOutputPath` / `BaseIntermediateOutputPath` 指到 `E:\ClassSoftwareHub 工作工具与产物\ClassSoftwareHub-Build\`（⛔ 不能在 csproj 里改，只有那层来得及生效；E 盘不存在时自动退回）。`dist\` 仍在仓库内 —— 发版脚本、`.iss`、更新文档都按这个路径写死。
- 版本号四处一字不差：`Core/ShellConfig.cs` 的 `ShellVersion`、csproj 的 `Version` / `InformationalVersion`、`installer/*.iss` 的 `DesktopVersion`、git tag（tag 带 `dv`，`.iss` 不带）。
- 发布前必须删 `dist\app\content`，且在 `dotnet publish` **之前**（`VerifyNoBundledContent` 是硬闸）。
- 预览迭代号按自然数累加：`insider1.9` → `1.10`，⛔ 不是 `2.0`。
- 测试工程在 `E:\Classsoftwarehub测试`，链接产品源文件不复制（`ProductDir` 只改一处），⛔ 别放进仓库（OneDrive 上云白烧配额）。
- 完整流程见 `BUILDING.md`。

### 10.05 更新文档怎么写

**起稿照 `docs/更新文档模板.md`**；范本是 `dv1.2.5-insider1.5`（Nick 2026-12-27 亲手改的那份，桌面稿 + `dist\release\notes.md`）。
两份都要落：桌面 `C:\Users\Programmer_Nick\Desktop\ClassSoftwareHub 更新文档 dv<版本>.md` 与 `dist\release\notes.md`
（后者**去掉 UTF-8 BOM**，发版脚本不剥 BOM）。

**结构**
- 首行配图 `![](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/download/dv<版本>/dv1.2.png)` → `# ClassSoftwareHub 桌面版 dv<版本> 预览版发布` → `## 前言` → `---` → `## 更新日志` → `## 其他内容`。
- `## 前言` 用无序列表：本次更新概要（一两句）/ 需要手动开启的功能怎么开（**按需**，本版没有就不写）/ 「安装包不附带软件清单，首次启动需联网获取。」。
- 前言后可按需放 GitHub 引用块 callout（`> [!TIP]`、`> [!CAUTION]` 等，放资源链接、注意事项、风险提醒）。**不是固定配置、不是每版都有**，写不写、写哪几个看实际情况，没有合适内容就整段不写。
- `## 更新日志` 分 `### 新增内容🎉：` / `### 变更优化🪄：` / `### Bug 修复🔨：` 三组，**哪组没有就整组删掉**；组与组之间用 `---`。
- `## 其他内容` 固定六行：网站 `https://classsoftwarehub.cn/`、备用域名 `https://classsoftwarehub.us.ci`、官网 `https://www.classsoftwarehub.cn/`、开发文档 `https://docs.classsoftwarehub.cn/`、爱发电 `https://ifdian.net/a/TinyNickCSHub`、此项目由人类构建（⛔ 不写 GitHub 主页 / Releases 两行）。

**条目**
- 格式 `- 【标题】：正文。（作者[@TinyNick](https://github.com/Tiny-Nick)）`，条目间空一行；标题**不加粗**，也不加【新增/优化/修复】前缀（分组已经说明了）。
- 标题用大白话的模块 / 功能名（「窗口材质」「软件投稿」「查阅单词」），不用内部代号、不用实现名。
- 同一功能的几个点**合成一条**（例：防撞提醒并进「U 盘工具」；收藏夹、历史记录、词典源优先级并进「查阅单词」）。
- 正文讲用户拿到什么、在哪、怎么用；可以两三句；被移除的能力可以直说（如「去掉了全屏功能」）。
- 作者写真实实现者并带 Markdown 链接（`[@Babala745](https://github.com/Babala745)`）；共同开发并排两个；拿不准就问，⛔ 别默认全挂 @TinyNick。

**口吻**
- 可以用「我们 / 您」，可以带主观评价与正面形容（「更加优雅」「更有设计感」「极大丰富」）。
- 面向用户：⛔ 不写实现细节、取舍理由、内部状态；禁自贬与免责。

**仍然有效的铁律**
- 只写净变化：基线是上一个同通道版本（预览对预览、正式对正式）；用户从没见过的中途状态、自己改自己、本版新功能内部的返工都不写。
- 预览版只写「更新日志」一段，⛔ 不写「新功能」段。
- ⛔ 正文禁用 HTML 注释；⛔ 首行配图前不加任何话（旧的「MD5 校验不过请切 GitHub 通道」已废）。
- 版本号四处别漏：首行配图 URL、配图 alt、一级标题、文件名。
- 发出去后要改正文：`PATCH /repos/c1201y/ClassSoftwareHub-Desktop/releases/<id>` 覆盖 body 再回读确认。

### 10.1 本地起一版看界面（一律用这条）

```powershell
Start-Process explorer.exe -ArgumentList '"E:\ClassSoftwareHub 工作工具与产物\ClassSoftwareHub-Build\bin\ClassSoftwareHub.Desktop\Debug\net10.0-windows10.0.26100.0\win-x64\ClassSoftwareHub.exe"'
```

- 交给常驻外壳后父进程是 `explorer.exe`，会话回收碰不到它。
- ⛔ 别在 bash 里直接调 `explorer.exe "路径"`（本机静默无响应，会被误判成被安全策略拦）。
- ⛔ 别用 `cmd /c start` + 后台 `sleep` 托住（会堆一串后台任务）。

---

### 10.5 首页公告（改完 push 即生效，不用发版）

- `公告/all.json` → 所有版本；`公告/<主版本>.json` → 该发行版；预览版完整号文件优先，但只在确实只想给某个预览构建看时才建。
- ⛔ 文件名必须与 `ShellConfig.ShellVersion` 精确一致，否则不生效也不报错。
- ⛔ 单向拉静态文件，不是云控：不上报、不统计、不做 A/B；⛔ 别加「已读回传」。
- 线路顺序 `raw → jsDelivr → fastly → gh-proxy`，成功入口记在 `%LOCALAPPDATA%\ClassSoftwareHub\notice-base.txt`，下次先试。生效有延迟：客户端 10 分钟内不重复拉 + CDN 缓存。
- ⛔ `IsClosable = false`：失效靠 `endsAt` 到点或从 json 删掉，不给关闭按钮。
- ⛔⛔ 一条公告只有 `Title`、`Message`、`ActionButton` 三个属性，⛔ 别碰 `Content`（自己拼 TextBlock = 把系统排版拆掉重做，每个边距多一个维护值）。写法照 WinUI Gallery：`<InfoBar IsOpen="True" Title="…" Message="…"><InfoBar.ActionButton><HyperlinkButton Content="…" NavigateUri="…"/></InfoBar.ActionButton></InfoBar>`；⛔ 别换成普通 Button 自己接 Click 调 `LaunchUriAsync`。
- 代码：`Services/NoticeFeed.cs`（拉取 + 回退 + 缓存）、`Data/Notice.cs`（解析）、`WelcomePage.RefreshNoticesAsync`（渲染）。

### 10.6 验证界面别信 `PrintWindow`

- `PrintWindow` 抓 WinUI 3 窗口会少一块（实测 1550×830 vs 实际 1938×1038），视觉结论一律以用户实际看到为准。
- 自己抓图用 `shot-rect.ps1` 截屏幕区域，截之前必须确认目标窗口在前台。

---

## 11. 已知技术债（看到别顺手改）

1. 函数图像两套实现（原生 1,396 行 vs 网页版 451 KB）—— 原生只剩「没装 WebView2」兜底，要么删要么冻结。
2. 侧边栏自绘拖拽引擎（`ToolSidebarWindow.xaml.cs` 整窗 3,142 行，拖拽约 1,330 行）—— 收益最大风险也最大（手感会变），放最后。
3. 深浅色判断散落 31 处 / 14 个文件 —— `ThemeHost.ThemeFor(external)` 可收敛，老代码没回头改。
4. `SettingsStore` 1,149 行 / 98 个设置字段 —— 合并成一次幂等基线可省约 60 行。
5. 打开工具的路有 4 条 —— 约定是「按 Id 反查工具表、别写 case」，case 仍留着。
6. 首页 8 张卡片逐张手写 —— 改 `ItemsRepeater` + 数据表可省约 200 行。
7. `in-app-links/article.md` 标识清单是手抄的 —— 可考虑由 `ToolCatalog` 与 `NavigateTagCore` 生成。

---

## 12. 待订正 / 待确认

- 系统优化页「应用更改」按钮尚未在真机上点过（会写 HKLM 并弹 UAC）。
- `tools/oobe.ps1` 正式版路径只做到静态验证，「装好的应用弹出向导」与「托盘退出后自动还原」仍需真机走一遍。
- 会话 id 用秒级时间戳，同一秒内新建两个会话会撞文件名（低危，修法：加两位随机后缀）。

---

## 13. 前瞻功能（Mercury）与新旧代码交替

> 2026-12-20 定：前瞻功能从第一天就为正式版转正准备，按「新旧并存、整块切换」设计。

- 新功能做成**独立完整的新模块 / 新页面 / 新窗口**，启用后用户用到的是一整套新实现；⛔ 不在旧文件里逐处加 `if (FeatureGate.IsEnabled(...))` 拼一个半新半旧的界面 —— 否则转正时只能到处拆分支、删旧代码。
- 入口只做一次分流：入口处判断 `FeatureGate.IsEnabled(key)`，决定走新实现还是原封不动的旧实现。新实现自己的类、文件、资源独立命名，⛔ 与旧实现共用可变状态或互相调用。
- 转正 = 入口分流固定走新实现 + 从 `FeatureGateCatalog.All` 移除该键（设置页卡片自动消失）+ 用 `FeatureGateRevision` 新代次清理旧开关值使之前手点「关」的用户也生效；旧实现整体退役。
- 升级不报错：设置解析一律容错（缺字段取默认、未知键忽略、非法值归一），旧配置读入不丢其他设置；⛔ 改已有字段的语义。
- 开关清单只改 `FeatureGateCatalog.All`；只删卡片而不改业务入口 = 功能被永久关闭（`Evaluate` 查不到定义直接返回 false）。


