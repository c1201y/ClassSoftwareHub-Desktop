# 桌面端开发导航

第一次改代码，先读[开发约定](../AGENTS.md)，再做下面的抽号示例。已有明确任务时，直接搜索[模块索引](MODULE_INDEX.md)里的功能名或文件名，记下 M 编号，在[变更影响清单](CHANGE_IMPACT.md)找到同一行的验收条件。只需阅读与任务有关的章节。

## 第一次在本机运行

在 Windows 上安装 Git、PowerShell 7、.NET 10 SDK 和 Windows SDK 10.0.26100。使用 **pwsh** 打开包含 [主项目](../ClassSoftwareHub.Desktop.csproj) 的目录。首次还原需要可用的 NuGet 源或完整缓存。无需发布密钥即可调试。

```powershell
git status --short
dotnet --list-sdks
./tools/verify-refactor.ps1 -ArchitectureOnly
./tools/verify-refactor.ps1 -LocalOutput
```

SDK 列表应包含 10.x。快速检查应显示 `Architecture checks passed`，完整检查最后应显示桌面构建成功。按 [BUILDING.md](../BUILDING.md) 从 Debug 输出启动。新用户离线时软件列表可能为空，联网加载后再判断。关窗后检查托盘，重新构建前退出正在运行的测试实例。

## 按任务选择入口

| 要做的事 | 从这里开始 | 改完再确认 |
|---|---|---|
| 修复已有功能 | [模块索引](MODULE_INDEX.md) → [职责边界](ARCHITECTURE.md) | 搜类名、XAML 事件、设置键、Id 和命令行入口，避免遗漏浮窗或旧路由 |
| 新页面、工具、设置或服务 | [模板与接入步骤](../templates/README.md) | M06 导航、M07 工具、M23 设置。接入侧栏还要检查 M08 |
| 调整主题、按钮或窗口 | [界面约定](../AGENTS.md) 和 [ThemeHost](../Services/ThemeHost.cs) | M38，深浅色、100% 与 150% 缩放、键盘、触控和重复打开 |
| 改软件投稿、预览图或图标 | [投稿与内容](ARCHITECTURE.md#投稿与内容) | M03、M04、M16，校验草稿、失败重试与缓存失效 |
| 改函数图像或 Markdown | [函数图像网页](../WebTools/function-plot/index.html)、[Mica 编辑器](../Views/Markdown/MicaEditorWindow.xaml.cs) | M12 原生兜底，M20 检查编辑、导出和演示，分别测离线及 WebView2 不可用 |
| 改应用内文章 | [文章来源](README.md#数据来源)、[投稿转换](../scripts/issue-to-doc.mjs)、[校验器](../scripts/validate-docs.mjs) | 例如文章库已检出到相邻目录，运行 `node scripts/validate-docs.mjs "../ClassSoftwareHub-Docs/文档库"`，再验 M19 阅读和跳转。不要传入本仓库的 docs |
| 修改共享协议 | [共享层约定](../Shared/README.md)、[接入说明](防滥用接入指南.md)、[喊话接口](教室喊话-服务端接口.md) | M28 和对应功能，核对链接源码的其他项目。只对模拟端或获准的测试端联调 |
| 修改更新、安装或发版 | [构建指南](../BUILDING.md)、[安装器](../installer/ClassSoftwareHub.iss)、[打包工作流](../.github/workflows/build-installer.yml) | M26。生成两份负载和清单后运行 `./tools/test-slim-migration.ps1 -Published`。发版文案用[模板](更新文档模板.md) |
| 修改开发检查 | [验证脚本](../tools/verify-refactor.ps1)、[暂存检查](../tools/check-staged.ps1)、[远端检查](../.github/workflows/desktop-checks.yml) | 在隔离副本分别试正常改动、违规依赖、重复方法、测试失败及部分暂存 |

## 示例：抽号结果在两个入口不一致

1. 搜索 M09，打开 [NumberDraw](../Core/NumberDraw.cs)。运行 `git grep -n 'NumberDraw.Draw' -- Pages Views`，找到[工具页](../Pages/Tools/PickNumberToolPage.xaml.cs)和[迷你窗口](../Views/Palette/MiniPickNumber.xaml.cs)。新建但尚未跟踪的文件另用编辑器查找。
2. 在工具页导入三人测试名单，开启不重复抽取，抽一人后再打开迷你窗口。两处共享记录，浮窗应沿用名单且不会重复抽到第一人。抽尽后重置，再回工具页核对历史。
3. 如果两处传入的名单不同，检查对应入口的输入处理。如果输入相同且抽取规则有误，在[质量测试](../tools/quality-checks/Program.cs)补失败样例，再改共享规则。只改浮窗焦点时不要动抽取算法。
4. 复测两处。若还调整了名单保存，追加 M23 的旧配置读写。把预期、实测和未测项写进交接记录。

## 本地检查

| 什么时候 | 在仓库根目录执行 | 能发现什么 |
|---|---|---|
| 编辑中 | `./tools/verify-refactor.ps1 -ArchitectureOnly` | 指定源码的依赖与入口违规，不能代替编译 |
| 交付代码前 | `./tools/verify-refactor.ps1 -LocalOutput` | 架构、源码审计、模块索引、质量测试、包测试和桌面 Debug 构建，失败即停 |
| 验证检查器与模板 | `./tools/source-audit/test.ps1` 和 `./tools/test-templates.ps1` | 扫描器正反例和模板片段，不会操作真实界面 |
| 修改启动壳 | `dotnet build Bootstrapper/ClassSoftwareHub.Bootstrapper.csproj -c Release -p:Platform=x64` | 单独编译启动壳，主项目构建不覆盖它 |

首次克隆运行 `./tools/enable-hooks.ps1`。如已有钩子，保留原配置，在原 pre-commit 调用 `pwsh -NoProfile -NonInteractive -File tools/check-staged.ps1` 并传递失败退出码。撤销本脚本配置用 `./tools/enable-hooks.ps1 -Disable`。提交检查在临时目录验证暂存快照，工作区通过但提交失败时，先对比 `git diff` 和 `git diff --cached`。

### 检查失败时

- **找不到模块或索引过期**　修改影响清单的验收文字或匹配规则、新增或移动文件、改变跨模块引用后，确认影响清单末列的首个匹配组，再在新开的 pwsh 窗口运行下列命令。查看生成差异，连同实际改动提交。不要手改生成文件。
- **DUP 或 PRIVATE_SINGLE**　检查至少 40 个词法单元相同的方法和只有一次标识符出现的私有方法。先查反射、绑定及条件编译，再决定复用或修正 [reviewed.txt](../tools/source-audit/reviewed.txt) 的对应行。
- **构建失败**　MSB3021 / MSB3027 先查文件占用。WMC9999 查[界面约定](../AGENTS.md)。还原失败先检查 SDK、网络与 NuGet 源。只有已还原且引用未变时才使用 `-NoRestore`。

```powershell
$env:ImportDirectoryBuildProps = 'false'
dotnet run --project tools/source-audit -c Release -- --write-map --check
git diff -- docs/MODULE_INDEX.md docs/CHANGE_IMPACT.md
```

## 交接记录

- 基准提交、模块编号、改动入口与保持不变的行为
- 复现步骤、预期与实际结果、已运行命令和失败原因
- 尚未验证的设备或环境、下一步可执行操作
- 回退提交或补丁、依赖顺序、回退后需复测的入口

## 文档维护

日常约定只写入 AGENTS，定位和命令只写在本页，跨模块行为写入架构指南，回归条件维护在影响清单。改名时同步更新引用。历史统计、个人路径和阶段计划留在提交记录中。[整理前的文档快照](https://github.com/c1201y/ClassSoftwareHub-Desktop/tree/d90c4bf93a55054777e638d14d3dbebbc2b46361/docs)可用于追溯旧版行为。
