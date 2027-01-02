# UI、交互与文案硬规则

本页适用于新增或修改的界面。优先保留已通过验收的页面行为，不以此为由批量重写历史 XAML。[AGENTS.md](../AGENTS.md) 是约束总纲；本页是可核对的实现和例外。依据 2027-01-02 源码重核旧版约定，旧版归档不再直接生效。

## 1. 控件与版式

<table class="mica-table"><tbody><tr><th>规则</th><th>反例</th><th>允许的特例、落点</th></tr><tr><td>原生控件优先：SettingsCard、SettingsExpander、InfoBar、ListView、GridView、ToggleSwitch</td><td>为模拟设置行手拼 Border / StackPanel / ToggleSwitch 或自造 Disabled、焦点和悬停状态</td><td>原生仍无法实现且维护者明确选择的交互；首页展示卡、软件下载软件卡和投稿预览图短列表保留原视觉</td></tr><tr><td>内容卡 CshCardStyle（圆角 4、默认 Padding 16,12），入口卡 CshNavCardStyle（圆角 8、默认 14,18）</td><td>把全部 Border 换成统一圆角或另起阴影样式；在 Style 外重写外壳</td><td>内容决定的局部内边距沿用现有档位；展示型卡和预览图短列表仅在指定入口例外</td></tr><tr><td>固定表单、可编辑输入与操作结果按页面职责放置；结果列表使用原生列表/InfoBar</td><td>为每条动态结果再堆一套手绘卡片；把已有计算、AI、磁盘结果全部改成阻断弹窗</td><td>既有实时结果、进度、列表保留；只在需要确认、独立编辑或集中查看时用对话框</td></tr><tr><td>默认按钮纯文字；并列命令或重名按钮必要时用图标，一屏最多三组</td><td>主 AccentButton 加装饰图标、只靠图标替代按钮含义、自绘状态点</td><td>CommandBar 算一组，保留 Tooltip 和 AutomationProperties.Name；FontIcon 取 E7/E8/E9，Win10 渲染验证</td></tr><tr><td>分栏用原生控件和一个分隔线（需要时 Border Width=1、DividerStrokeColorDefaultBrush）</td><td>左右各再铺一张不同的卡片底、重复层叠圆角</td><td>已验收的大布局保持，不随手统一</td></tr><tr><td>主题资源和控件视觉走 App.xaml / ThemeHost / ThemeBrush</td><td>写死每个页面的颜色、描边、透明度，只换主题时出现新旧视觉</td><td>插画、颜色选择器样本、图标、品牌和编辑内容有指定颜色时可保留，注明具体用途</td></tr></tbody></table>

指定视觉例外的实物入口：`Pages/WelcomePage.xaml`、`Pages/WelcomePageV2.xaml`、`Pages/SoftwarePage.xaml`；`Views/Submit/Steps/SubmitExtraPage.xaml.cs` 的预览图短列表（最多 5 项、结构固定、不选择，沿用圆角 6 与 1px 描边）；Markdown 当前编辑/演示外壳以 `Views/Markdown/MicaEditorWindow` 和 `MicaPresentationWindow` 为准，网页编辑区域不要求原生复刻，外壳继续原生。旧文档中的 Typedown/MarkdownStudio 类名不是现行入口。不要把例外样式扩展到其他页面。

### 页面骨架（母版 AutoShutdownPage）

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
      </StackPanel>
      <!-- SettingsCard 或 CshCardStyle 等既有样式 -->
    </StackPanel>
  </Grid>
</ScrollViewer>
```

- 中列 MaxWidth=960，不对中列另设水平居中或右对齐。内部 Grid 留白；底部为自滚内容时留 24，其余留 44；不把底部滚动空间当 ScrollViewer.Padding。
- 页头默认没有副标题；样式或内容有指定差异时维持已验收设计。SettingsCard.Description 长句用能换行的 TextBlock。正文不加粗，分组标题、页面标题仍按原生层级。
- 新增主导航沿 `Pages/ShellPage.xaml` 原生 TitleBar、ToolCatalog / NavLayout 和 Frame.CacheSize=2；`SyncSelectionFromFrame` 防止深链返回后选中状态错误。不要再创造第二套主标题栏或把工具窗口硬塞入页面；`WindowChrome` 负责既有浮窗/系统窗口互操作，不是要在此轮改掉的旧代码。
- 侧栏唯一模块清单 `Data/SidebarModule.cs` / `SidebarModules.All`，五类 Kind（Palette/Page/Window/Action/Panel）。开关型动作使用 Action + Flyout + 原生 ToggleSwitch（不是新的 Kind）；关闭菜单后恢复自动收起。迁移 revision 只增不复用，现有版本值以 `EnsureNewSidebarModules` 为准（不要照抄旧 rev16）。

## 2. 对话框、模板与生命周期

- 一个确认弹窗只承载一个明确的实际操作；多个按钮可表示确认/取消同一操作，不混入彼此无关的系统修改。即时保存型编辑关闭时给「关闭」，不要制造假的「完成／取消」；需要取消未提交编辑时仍保留真实取消能力。永久删除或系统修改继续使用不可关闭的明显风险提示。
- ContentDialog 设置正确 XamlRoot、所属窗口 ActualTheme（静态调用用传入的根）和原生按钮样式；App.xaml 隐式样式 BasedOn DefaultContentDialogStyle。不要因旧文本机械写死每个弹窗圆角，也不要覆盖原生模板来调手感。长列表限高必须明确是物理像素还是逻辑视图尺寸，再按 RasterizationScale 转换，避免重复换算；在 100%、150% 缩放和跨屏实测。参考 [Microsoft XamlRoot.RasterizationScale](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.xamlroot.rasterizationscale) 与 [窗口尺寸单位说明](https://learn.microsoft.com/en-us/windows/apps/develop/ui/windowing-overview)。旧文档关于 XamlRoot.Size 的单位口诀不作为全局公式。
- XAML 编译器：出现 WMC9999，无行号时先查 ComboBox.ItemTemplate 中 x:Bind、跨文件 Page.Resources BasedOn、模板内同名 x:Name/绑定路径。SettingsExpander.Items 内避免 ItemsRepeater+DataTemplate。采用已有项目成功模式，完整编译验证，不能拿仅 C# Compile 代替。
- 跨窗口画刷使用 ThemeBrush.Get，ActualThemeChanged 不同步替换 SystemBackdrop。Mica 使用 Base。需要立即得到主题时用 ThemeHost.ThemeFor(external)。仅 ToolPaletteWindow/ToolSidebarWindow 走外部组件单独主题，其他走应用主题。
- DispatcherQueueTimer 保存在字段并在离页/关闭时停止。后台任务可取消，UI 对象和 UI 集合更新回 UI 线程；回填前核对当前请求和对象仍有效。解绑事件、停止 WebView2、释放窗口/原生资源按所属模块处理；不能用强制 GC 代替解除引用。

## 3. 用户文案

<table class="mica-table"><tbody><tr><th>位置</th><th>标准</th><th>反例或边界</th></tr><tr><td>按钮</td><td>确认清理、暂不清理、关闭等书面语，写明动作</td><td>知道了、搞定、再来一下；不要把取消误写成已完成</td></tr><tr><td>标题 / 卡片说明</td><td>不复述标题；卡片说明不超过 20 字，讲操作或后果</td><td>什么叫本功能、开发过程和取舍；复杂风险说明可另放常驻 InfoBar，不能为字数省略后果</td></tr><tr><td>页头</td><td>默认不写副标题；工具最多 25 字</td><td>两三段解释或页尾“· 说明”堆文字</td></tr><tr><td>正文</td><td>书面语，无第二人称、感叹号和开发者自白</td><td>口号、无关技术解释；用户原始输入、错误原文、指定回声洞文案、教学内容和发布说明不机械套用此规则</td></tr><tr><td>操作风险</td><td>用用户能看懂的语句说清后果，系统修改、永久删除常驻警示</td><td>隐藏风险、以专业名词替代清晰后果；日志可保留错误细节但不得泄露秘密</td></tr></tbody></table>

用户输入的路径与报错原文需保留，不用 lint 机械改写。README 面向使用者，技术细节归开发文档，发布说明按独立规范与更新模板。所有警示、对话框、键盘导航、触控和辅助功能名称均要实机验证。

## 4. 验收

- 主导航返回、深链与工具窗口恢复选中项；同一任务从多个入口打开行为一致。
- 深浅色、100%/150% 混合缩放，普通和外部组件主题分别切换；本机正常实际显示为准。
- 主窗口前台确认后用屏幕区域截图或真实交互验证。PrintWindow 在 WinUI 3 上可能缺少内容，不作为唯一视觉证据。UIA 自动化应先断言目标窗口确实前台，不把控件存在视为可交互。
- `source-audit --governance-report` 的 XAML 与文案提示只是待人工确认的定位线索，不会把合法的指定视觉和原文变成失败；不要批量替换颜色值、间距或文案来让报告安静。
