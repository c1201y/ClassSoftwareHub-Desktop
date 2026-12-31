# 接手桌面端

先读 [AGENTS.md](../AGENTS.md) 对应章节和[架构指南](ARCHITECTURE.md)。在仓库根目录执行 git status --short、git diff --stat 和 git diff --cached --stat，保留已有修改与未跟踪文件。给本批写一条可观察的验收条件，记录旧行为再动手。

| 任务 | 先打开 | 还要查 |
|---|---|---|
| 修已有功能 | [模块索引](MODULE_INDEX.md) 按中文功能或文件名检索 | 用相同编号在[变更影响清单](CHANGE_IMPACT.md)确认必测项，再查引用方。双入口保留各自的可见差异 |
| 新页面、工具、设置、服务 | [可编译示例](../templates/README.md) | 新 Id 要查 Data/ToolDef.cs、Data/SearchIndex.cs、Pages/ShellPage.xaml.cs 和可选 Data/SidebarModule.cs，旧配置与缺省值各测一次 |
| 调整主题或窗口 | M38 与 AGENTS 第 1、4、5 节 | 主页卡片例外、外窗独立主题、卸载解绑、双屏和缩放 |
| 变更公共协议 | M28 与 Shared/README.md | 查全部 csproj 的链接引用、旧客户端、失败与重试。未授权时不执行同步、发布或生产请求 |
| 网页工具 | M12 的 WebTools/function-plot/index.html，M20 的 WebTools/mica/index.html、export.html 和 presentation.html | 同查 Web/shell-shim.js、MainWindow.Web.cs，验证 WebView2 不可用、离线资源、原生兜底和导出 |
| 文档投稿和校验 | scripts/issue-to-doc.mjs、scripts/validate-docs.mjs | 对照 .github/workflows/doc-submission.yml 与 validate-docs.yml，使用样例数据再测 M19 阅读 |
| 安装与构建 | BUILDING.md、ClassSoftwareHub.Desktop.csproj、Bootstrapper/Program.cs、installer/ClassSoftwareHub.iss | .github/workflows/build-installer.yml、installer/Legal.rtf、Assets 与 M26，完整和精简版本分别在快照机验证 |
| 修改开发检查 | tools/verify-refactor.ps1、tools/source-audit、tools/check-staged.ps1 | 同查 .github/workflows/desktop-checks.yml，隔离仓库各试违规依赖、重复方法、失败测试和正常提交 |

## 示例路径

改抽号时从 M09 的 Core/NumberDraw.cs 开始，核对 Pages/Tools/PickNumberToolPage.xaml.cs 和 Views/Palette/MiniPickNumber.xaml.cs 两处调用。用固定名单验证抽尽、重置和历史。若改动涉及工具入口或侧栏，追加 M07、M08；若涉及持久化，追加 M23。

## 本地检查

在 Windows、PowerShell 7、.NET 10 SDK 和项目要求的 Windows SDK 环境中，从根目录执行。第一次还原需要可用的 NuGet 源或完整缓存。完整检查会构建桌面 Debug 版。

~~~powershell
./tools/verify-refactor.ps1 -ArchitectureOnly
./tools/verify-refactor.ps1 -LocalOutput
./tools/source-audit/test.ps1
./tools/test-templates.ps1
~~~

新增文件、重命名、跨模块引用或调整清单后，先修正 CHANGE_IMPACT.md 匹配规则，再重建索引并审阅差异。文件只归入第一个匹配组，核实所属功能。生成器不分析工具目录、第三方网页、资源、重解析点或运行时动态调用。

~~~powershell
$env:ImportDirectoryBuildProps = 'false'
dotnet run --project tools/source-audit -c Release -- --write-map --check
git diff -- docs/MODULE_INDEX.md docs/CHANGE_IMPACT.md
~~~

## 本地提交保护

首次克隆执行 ./tools/enable-hooks.ps1。已有其他钩子时脚本会停止，请把 pwsh -NoProfile -NonInteractive -File tools/check-staged.ps1 接到现有 pre-commit 并传递退出码。撤销本脚本设置用 ./tools/enable-hooks.ps1 -Disable。仅影响当前仓库。Git 客户端的 PATH 需包含 pwsh、dotnet 和 git。

提交时在临时目录导出 Git 暂存快照。首次纳入本套检查时要同时包含其依赖文件。未暂存的修复不会进入检查。依赖校验限定在 verify-refactor.ps1 声明的入口。源码扫描拦截至少 40 个词法单元完全相同的新增方法组及单次出现的私有方法候选，已登记的路径和方法名豁免。检查过期或新发现时先核对逻辑，勿批量重写 reviewed.txt。无效索引、测试失败或构建失败会中止提交。Git 本地钩子可被跳过，拉取请求工作流提供第二次检查，合并保护另由远端配置。

## 交接记录

- 记录基准、改动路径、模块编号、引用方和保留差异。
- 列出命令、退出码、通过数、人工操作和预期与实际差异。未测项写明缺少的设备或账号。
- 附独立补丁与回退顺序。先验证反向应用，再按依赖逆序撤销本批。
