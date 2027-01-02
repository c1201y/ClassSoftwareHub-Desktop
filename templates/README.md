# 示例工程片段 · 行数统计

这组模板组合成一个可运行的行数工具和一个偏好页面。源文件带 .tpl 后缀，桌面端不会自动编译它们。按以下路径复制到开发分支，去掉末尾 .tpl。先确认同名文件与工具 Id 未被使用。若要换名，同步修改 XAML 的 x:Class、类名、构造函数、工具注册和测试。

| 类型 | 模板 | 落点和接入 |
|---|---|---|
| 服务 | Services/SampleService.cs.tpl | 放入 Services。同步处理文本，取消时抛 OperationCanceledException，不读全局状态 |
| 设置 | Services/SampleFlagConverter.cs.tpl、Settings/AppSettings.cs.tpl | 前者放入 Services，后者只插入 Services/SettingsStore.cs 的 AppSettings 类体。缺值默认关闭，异常值只回退该字段 |
| 页面 | Pages/SamplePage.xaml.tpl 与 .xaml.cs.tpl | 放入 Pages。宿主可调用 Frame.Navigate(typeof(SamplePage))，正式入口同时核对 ShellPage 的标签映射、导航与搜索。页面加载时读设置，卸载时解除订阅 |
| 工具 | Tools/SampleToolPage.xaml.tpl 与 .xaml.cs.tpl、Tools/ToolDef.cs.tpl | 前两份放入 Pages/Tools，最后一份插入 Data/ToolDef.cs 的 ToolCatalog.All 集合；由工具表发现，不重复添加分支 |
| 测试 | Tests/Example.csproj.tpl、Tests/Program.cs.tpl | 运行下方脚本组装隔离工程。转正式测试时把服务和转换器链接到 tools/quality-checks，迁移断言到已有 Check，避免复制业务实现 |

~~~powershell
./tools/test-templates.ps1
~~~

脚本校验 XAML 类名并在临时目录编译服务、转换器和设置片段。测试使用精简 AppSettings，覆盖空文本、换行、取消、旧字段、未知键、错误对象值和往返保存。它不启动 WinUI。集成后更新 M07、M23 和实际业务组的路径规则，重建模块索引并运行完整检查。分别打开两个页面，关闭空行开关时输入三行且中间留空，结果应为 2 行。开启后应为 3 行，重启后选择仍保留。不要把示例 Id 或测试设置随产品发布。

新增模板先核对 [UI 与文案硬规则](../docs/UI_GUIDE.md)、[开发检查与技术债冻结](../docs/DEVELOPMENT_GUARDS.md)。模板不得引入新的禁止方向依赖、空 catch 或把既有视觉例外复制到另一页面。
