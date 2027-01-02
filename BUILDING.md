# 构建、打包与发布

日常改代码只需完成[本地检查](docs/START_HERE.md#本地检查)和对应模块回归。以下命令从仓库根目录运行。桌面项目目标为 Windows x64，框架和最低系统版本见[项目文件](ClassSoftwareHub.Desktop.csproj)。启动壳是独立的 .NET Framework 4.8 项目。

具体版本号/代号、已发布资产不可覆盖、签名来源和更新说明见 [版本与发版规范](docs/发版与版本规范.md)。本页只保留构建与恢复执行步骤。

## 调试运行

使用 Windows、PowerShell 7、.NET 10 SDK 和 Windows SDK 10.0.26100。先确认 `dotnet --list-sdks` 可见 10.x。运行过完整检查便可直接执行第二行。

```powershell
./tools/verify-refactor.ps1 -LocalOutput
& './bin/Debug/net10.0-windows10.0.26100.0/win-x64/ClassSoftwareHub.exe'
```

直接运行 `dotnet build` 时，[Directory.Build.props](Directory.Build.props) 会在存在 E 盘时重定向输出，以构建日志中的实际目录为准。不要用 `-t:Compile` 代替完整 XAML 构建。若出现 MSB4175 / MSB6001，可在新终端设置 `$env:MSBUILDDISABLENODEREUSE = '1'` 后重试。

## 构建两种安装包

需要 Node.js、Inno Setup 6 和启动壳的 .NET Framework 4.8 引用程序集。参考[打包工作流](.github/workflows/build-installer.yml)。推荐用干净工作区，先检查 dist。发布命令会覆盖已有文件并保留旧文件。不要混用上一次的负载，尤其是残留的 content 目录。保留有用的产物后再换空目录。

在单独的 pwsh 会话中按顺序执行。脚本会在缺少工具、目录已有内容或任一步失败时停止。默认生成社区版，不依赖任何密钥。

```powershell
$ErrorActionPreference = 'Stop'
$env:ImportDirectoryBuildProps = 'false'
$iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (!$iscc) {
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
              "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (!$iscc) { throw '未找到 Inno Setup 6，请检查安装位置' }
Get-Command node,dotnet | Select-Object Name,Source
foreach ($dir in 'dist/app','dist/app-slim','dist/boot','dist/installer') {
    if (Test-Path $dir) { throw "请先保留已有产物并换用干净工作区 $dir" }
}
$stamp = ''
# 仅正式构建环境由维护者预先提供 CSH_BUILD_SECRET
if ($env:CSH_BUILD_SECRET) {
    $stamp = node tools/build-stamp.mjs
    if ($LASTEXITCODE -or !$stamp) { throw '构建标记生成失败' }
}
dotnet build Bootstrapper/ClassSoftwareHub.Bootstrapper.csproj -c Release -p:Platform=x64
if ($LASTEXITCODE -or !(Test-Path dist/boot/ClassSoftwareHub.Boot.exe)) { throw '启动壳构建失败' }

foreach ($name in 'app','app-slim') {
    $full = ($name -eq 'app').ToString()
    dotnet publish ClassSoftwareHub.Desktop.csproj -c Release -r win-x64 -p:Platform=x64 `
        "-p:SelfContained=$full" "-p:WindowsAppSDKSelfContained=$full" -p:PublishTrimmed=false `
        "-p:CshBuildStampB64=$stamp" -o "dist/$name"
    if ($LASTEXITCODE) { throw "发布失败 $name" }
}
node tools/gen-slim-manifest.mjs dist/app dist/app-slim dist/runtime-leftovers.txt
if ($LASTEXITCODE) { throw '生成迁移清单失败' }
./tools/test-slim-migration.ps1 -Compiler $iscc -Published
& $iscc installer/ClassSoftwareHub.iss
if ($LASTEXITCODE) { throw '完整包打包失败' }
& $iscc installer/ClassSoftwareHub.iss '/DPayloadDir=..\dist\app-slim' /DSlim=1
if ($LASTEXITCODE) { throw '瘦包打包失败' }
Get-ChildItem dist/installer/*.exe | Select-Object Name,Length
```

预期看到 `PASS published`、特殊路径退出码测试通过和两个安装器。测试在副本中移动和恢复差异文件，不能代替快照机实际安装。软件清单仅联网获取，新机断网时显示等待或失败状态，恢复网络后由 ContentStore.Changed 刷新。保留项目的 VerifyNoBundledContent 检查。

## 瘦包优先与故障恢复

| 情况 | 预期和处理 |
|---|---|
| 本机满足瘦包要求 | 先检查同目录的 .NET 10 与 ASP.NET Core 10、Windows App Runtime 和 VC++ x64，具体判定见 [SlimPackageGate](Shared/Updating/SlimPackageGate.cs) 和[安装器](installer/ClassSoftwareHub.iss)。瘦包优先，完整包兜底 |
| 已装完整包 | 只向带 `-slim-m1-` 标识的更高版本迁移。已装瘦包仍可使用旧格式瘦包。形态冲突或缺运行库时用完整包，缺可用包应明确提示 |
| 清单或旧文件异常 | 拒绝迁移。旧运行库哈希不同、未知根目录 DLL 或路径异常可能导致再下载完整包。不要改名绕过限制 |
| 瘦包安装失败 | 下一次检查重试同版完整包。完整包也失败才跳过这一版。区分取消、等待重启和启动壳回滚 |
| 发现 .runtime-backup | 暂停瘦包重试，先备份整个安装目录并用完整包修复。journal.txt 记录编号、SHA-256 和相对路径，对应编号.bak。只在目标缺失且哈希匹配时人工恢复，不覆盖同名文件。确认应用正常后将备份移出安装目录 |

发版前在隔离快照机验证新装、完整包转瘦包、瘦包续升、缺运行库、升级中断、回滚后再启动。检查用户自行放入的文件、旧配置和已有备份。保留可还原的快照。

## 版本和发布预演

1. 对齐 [ShellVersion](Core/ShellConfig.cs)、项目中的 Version / InformationalVersion、安装脚本中的 DesktopVersion。AssemblyVersion / FileVersion 使用四段数字。仅发布标签加 dv 前缀，预览迭代按自然数递增，例如 insider1.9 后为 insider1.10。
2. 正式构建使用授权环境生成的 CshBuildStamp，提交或版本变化后重新生成。它用于后端识别构建来源，Windows 文件签名另行核实。切勿在命令历史、源码或日志里粘贴密钥。
3. 按[更新模板](docs/更新文档模板.md)准备 UTF-8 无 BOM 的 dist/release/notes.md。只写相对上一同通道版本的净变化，同一功能合并，删除空分组，替换真实作者、版本和配图。首行配图地址要与标签及上传文件名一致。
4. 先运行下列本地预演。它会写入同名 .md5 文件，不创建线上 Release。示例从当前源码读取版本。

```powershell
$version = [regex]::Match((Get-Content Core/ShellConfig.cs -Raw), 'ShellVersion\s*=\s*"([^"]+)"').Groups[1].Value
if (!$version) { throw '找不到版本号' }
$tag = "dv$version"
$channel = if ($version -match '-insider') { 'insider' } else { 'stable' }
$base = "dist/installer/ClassSoftwareHub-Setup-$tag"
node tools/publish-release.mjs --dry-run --tag $tag --channel $channel `
    --installer "$base.exe" --slim "$base-slim.exe" `
    --image dist/release/dv1.2.png --notes dist/release/notes.md
if ($LASTEXITCODE) { throw '预演失败，请核对参数和文件' }
```

发布工具识别安装器内的 CSH-Migrate1 后才为瘦包和校验文件添加 m1。保留完整包排在瘦包前面的资产命名，避免老客户端取错 MD5。不要手工给旧包补标识。

仅在有发布授权时，核对目标仓库、已推送的提交、指向该提交的标签和通道。在配置好 GITHUB_TOKEN 或 GH_TOKEN 的发布环境中去掉 `--dry-run`。发布后核对两份安装器、同名校验文件、正文配图和预发布状态。
