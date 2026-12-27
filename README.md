<!--markdownlint-disable MD001 MD033 MD041 MD051-->

<div align="center">

# <img src="Assets/AppIcon-512.png" width="30" height="30" alt="" /> ClassSoftwareHub 桌面版

![Banner](Assets/dv1.2.png)

[![Stars](https://img.shields.io/github/stars/c1201y/ClassSoftwareHub-Desktop?label=Stars)](https://github.com/c1201y/ClassSoftwareHub-Desktop)
[![正式版 Release](https://img.shields.io/github/v/release/c1201y/ClassSoftwareHub-Desktop?style=flat-square&color=%233fb950&label=正式版)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)
[![测试版 Release](https://img.shields.io/github/v/release/c1201y/ClassSoftwareHub-Desktop?include_prereleases&style=flat-square&label=测试版)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/)
[![下载量](https://img.shields.io/github/downloads/c1201y/ClassSoftwareHub-Desktop/total?style=social&label=下载量&logo=github)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)<br/>
![.NET 版本](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
![Windows](https://img.shields.io/badge/Windows-10%201809%2B-0078D6?style=flat-square&logo=windows)
[![主要语言](https://img.shields.io/github/languages/top/c1201y/ClassSoftwareHub-Desktop?style=flat-square)](https://github.com/c1201y/ClassSoftwareHub-Desktop/search?l=c%23)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](LICENSE.txt)

ClassSoftwareHub 桌面版是一款面向班级电教委员与机房维护场景的 Windows 客户端，将**软件下载**、**课堂工具**、**系统维护**与**常用操作**汇集在同一窗口。<br/>
界面基于 WinUI 3 原生控件构建，遵循 Windows 系统观感；单 exe 运行，安装包不附带内容包。

#### [🌐 官方网站](https://www.classsoftwarehub.cn/) | [🚀 软件下载](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest) | [📚 帮助文档](https://docs.classsoftwarehub.cn/) | [🐛 提交反馈](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues/new/choose)

#### [💬 QQ 群：487903798](https://qm.qq.com/q/wByO7XG8Wk) | [🛒 软件下载站](https://classsoftwarehub.cn/) | [🧭 备用域名](https://classsoftwarehub.us.ci)

#### [🖥 网页版源码](https://github.com/c1201y/ClassSoftwareHub) | [🪟 Windows 7 移植版](https://github.com/c1201y/ClassSoftwareHub-windows7) | [🧩 跨平台版](https://github.com/HelloCHLdev/ClassSoftwareHubCrossPlatformEdition) | [📄 官网源码](https://github.com/Tiny-Nick/ClassSoftwareHub-OfficialWebsite-Preview)

</div>

## 功能

> [!TIP]
>
> 您可以查看 [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/) 了解功能细节与使用方法。

### 软件获取

- [x] 按分类浏览或按名称检索软件清单，详情页展示简介、版本、体积、系统要求与多个下载来源
- [x] **任务进行**：下载、安装与清理进度统一在一处展示，离开页面不中断
- [x] **软件投稿**：按步骤提交软件，支持从 GitHub 仓库自动读取信息，审核通过后进入清单
- [x] **GitHub 本地加速**：提供软件加速与全局加速两种模式，退出时自动还原（需在「Mercury 前瞻功能」中开启「本地反代」）

### 课堂工具

- [x] **随机抽号**：按学号范围或班级名单抽取，支持一次抽多个、抽过不重复与随机分组，并保留抽号记录
- [x] **课堂计时器**：计时显示到毫秒，可添加多个时间标记，设置项与操作区并列排布
- [x] **全屏时钟**：按屏幕比例预览外观，可自定义背景图与蒙版
- [x] **函数图像**：支持显函数、隐函数、不等式、极坐标与参数方程，以及平行线、垂线与切线作图
- [x] **方程求解**与**化学方程式配平**
- [x] **教室喊话**：向同一配对码的设备发送通知，可将内容固定为桌面便签，并保留喊话记录
- [x] **PowerPoint 触控优化**：放映时轻点翻页、上下滑动切换页面、长按弹出放映菜单

### 系统维护

- [x] **磁盘空间**：按占用面积展示目录结构，逐层下钻并查看占用列表
- [x] **系统修复**、**系统优化**与**系统功能**：集中提供常用修复命令、整机设置与系统开关
- [x] **虚拟内存**与 **AppData 管理**：按驱动器调整分页文件大小，按占用排序列出可安全清理的缓存目录
- [x] **幽灵文件清理**与**文件哈希校验**：清理无法删除的残留条目，拖入文件即得 MD5、SHA-1、SHA-256 与 SHA-512 并与官方校验值比对
- [x] **自动关机**：按星期设定关机时间点，支持延迟关机与系统原生滑动关机
- [x] **白板专杀**与**程序专杀**：按时间点结束希沃白板 5 或指定程序的后台驻留进程
- [x] **U 盘工具**：插入 U 盘时显示设备容量与最近 30 天的文档，可直接打开文件或安全弹出
- [x] **.NET 环境**：查看本机已安装的 .NET 运行时与相关组件

### 效率与助手

- [x] **查阅单词**：自适应分栏，支持输入类型判断、词典源优先级、收藏夹（默认夹与两级自建夹）与按日期分组的历史时间线，另有单列版快速查词浮窗
- [x] **Markdown 写作**：所见即所得编辑，支持源码模式、大纲、查找替换、演示播放，可导出 HTML、PDF 与纯文本
- [x] **QR 局域网传输**：把链接或本机文件生成二维码，同一局域网内扫码即可打开或下载
- [x] **图片取色**与**文件快搜**：提取图片配色并单击复制色值；按文件名即时搜索本机文件
- [x] **截屏贴图**与**自由视角**：框选标注、复制、保存或钉图；将当前画面抓成可缩放的全屏视图
- [x] **文档库**与 **Hub AI**：检索电脑优化与使用技巧图文教程；Hub AI 就本机情况与程序功能提供只读建议（需在「设置 → Hub AI」中配置模型服务）

### 桌面与界面

- [x] **侧边栏**与**快捷应用**：可贴靠屏幕任意一边，模块清单与顺序在「侧边布局」中调整
- [x] **灵动岛**与**悬浮按钮**、**新版主页**（需在「Mercury 前瞻功能」中开启）
- [x] **磨砂玻璃**、**启动画面**开关与**关闭窗口收进托盘**
- [x] **全站搜索**（`Ctrl + K`）、**初次配置向导**与**独立更新日志窗口**
- [x] **关于页**集成反馈中心、更新日志、链接测速、授权与条款
- [ ] ……

## 软件截图

> 界面截图取自 dv1.2.5，按默认的深色主题展示；界面可能随版本调整。

### 主界面

##### 1. 首页

![软件截图 - 首页](Assets/screenshots/home.png)

##### 2. 软件详情

![软件截图 - 软件详情](Assets/screenshots/software-detail.png)

<details>
<summary>查看更多软件截图……</summary>

### 功能合集

##### 1. 桌面多工具同屏

图片取色、Markdown 编辑器、常用工具（随机抽号）、侧边工具栏与 U 盘接入浮窗同屏使用。

![软件截图 - 桌面多工具同屏](Assets/screenshots/collage-desktop.png)

##### 2. 独立小窗与浮窗

QR 局域网传输、文件快搜、文件哈希校验与查阅单词浮窗同时打开，互不遮挡。

![软件截图 - 独立小窗与浮窗](Assets/screenshots/collage-windows.png)

##### 3. 截屏贴图与自由视角

框选区域即可标注并复制，也可进入自由视角放大查看画面细节。

![软件截图 - 截屏贴图与自由视角](Assets/screenshots/collage-screenshot.png)

### 更多页面

##### 1. 电教指南库

![软件截图 - 电教指南库](Assets/screenshots/docs-library.png)

##### 2. 查阅单词

![软件截图 - 查阅单词](Assets/screenshots/dictionary.png)

##### 3. GitHub 本地加速

![软件截图 - GitHub 本地加速](Assets/screenshots/github-acceleration.png)

##### 4. 关于

![软件截图 - 关于](Assets/screenshots/about.png)

### 启动画面

<p align="center">
  <img src="Assets/launch.png" width="520" alt="软件截图 - 启动画面" />
</p>

</details>

## 开始使用

**首先，请确保您的设备满足以下要求：**

- Windows 10 1809（Build 17763）或更高版本，64 位
- 安装包自带所需运行库，无需另行安装
- 安装包不附带软件清单，首次启动需联网获取
- WebView2 运行时为可选组件，仅在应用内显示网页时用到；缺少时不影响主要功能，安装向导会提供安装指引

> [!IMPORTANT]
>
> **详细安装说明请参阅 [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/)。**
>
> Windows 8.1 及更早系统请使用 [Windows 7 移植版](https://github.com/c1201y/ClassSoftwareHub-windows7)。

对于普通用户，可以在以下渠道下载，请根据自身网络环境选择：

- [**GitHub Releases（推荐）**](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)
- [ClassSoftwareHub 网站](https://classsoftwarehub.cn/)
- [备用域名](https://classsoftwarehub.us.ci)

## 更新

程序自行检查新版本，并提供两条更新通道：

| 通道 | 说明 |
| --- | --- |
| **稳定通道** | 仅接收正式发布的版本 |
| **Insider 通道** | 新功能先在预览通道提供，稳定性略低于正式版本 |

更新不会强制进行。检测到新版本时先询问，可选择立即更新、后台下载或稍后处理；也可设为下载完成后自动安装。需要回退时，可在「设置 → 更新」中用本地留存的安装包装回较早版本。

## 获取帮助＆加入社区

您可以访问以下页面**获取帮助**，也可以加入 QQ 群 **487903798** 寻求帮助与交流：

- [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/)
- [ClassSoftwareHub 网站](https://classsoftwarehub.cn/)

[![GitHub Issues](https://img.shields.io/github/issues-search/c1201y/ClassSoftwareHub-Desktop?query=is%3Aopen&style=flat-square&logo=github&label=Issues&color=%233fb950)](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues)
[![提交 Issue](https://img.shields.io/badge/Issue-新建问题或建议-0078D6?style=flat-square&logo=github&logoColor=white)](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues/new/choose)
[![加入 QQ 群](https://img.shields.io/badge/QQ%E7%BE%A4-487903798-%230066cc?style=flat-square&logo=TencentQQ)](https://qm.qq.com/q/wByO7XG8Wk)
[![爱发电](https://img.shields.io/badge/爱发电-支持作者-946ce6?style=flat-square)](https://ifdian.net/a/TinyNickCSHub)

如果您确定遇到的问题是 **Bug**，或要提出一项**新功能**，请[提交 Issue](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues/new/choose)，并附上系统版本与复现步骤；也可在 QQ 群中反馈。如果这个项目对您有帮助，欢迎在 [爱发电](https://ifdian.net/a/TinyNickCSHub) 支持作者。

## 开发

本项目目前开发状态：

| 分支 | 开发状态 | 当前版本 |
| --- | --- | --- |
| [`main`](https://github.com/c1201y/ClassSoftwareHub-Desktop/tree/main) | 正在此分支上维护版本 **dv1.2 - Sirius** | [![正式版](https://img.shields.io/github/v/release/c1201y/ClassSoftwareHub-Desktop?style=flat-square&color=%233fb950&label=正式版)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest) |

> 以下内容面向开发者、贡献者与自行构建者；仅使用软件请阅读至「获取帮助＆加入社区」即可。

本项目为单 exe 的 Windows 桌面客户端，无自建后端：界面基于 WinUI 3 原生控件构建，软件清单与公告从站点仓库在线获取、文档库按需读取，更新通过 GitHub Releases 分发。

### 项目概览

| 项    | 说明                                                                     |
| ---- | ---------------------------------------------------------------------- |
| 目标框架 | `net10.0-windows10.0.26100.0`，最低支持 Windows 10 1809（Build 17763），x64    |
| 界面框架 | Windows App SDK（WinUI 3）                                               |
| 代码规模 | 约 460 个 C# 文件、130 余个 XAML 文件，合计约 17 万行                                 |
| 解决方案 | `ClassSoftwareHub-Desktop.sln`，包含主程序 `ClassSoftwareHub.Desktop.csproj` |
| 启动壳  | `Bootstrapper/`（.NET Framework 4.8）：主程序启动前检测运行库，缺少时以中文说明并尝试用本地缓存包回滚    |
| 安装包  | Inno Setup 6：完整包自包含运行库；另提供框架依赖的瘦包（体积约三分之一）                             |
| 内容来源 | 软件清单与公告读取自站点仓库 `c1201y/ClassSoftwareHub`，文档库存放于本仓库 `文档库/`，安装包不附带任何内容   |
| 更新通道 | 稳定通道（正式版）/ Insider 通道（预览版），均通过 GitHub Releases 分发并支持离线回滚               |

### 技术栈与依赖

| 组件                                                                                              | 用途                                  |
| ----------------------------------------------------------------------------------------------- | ----------------------------------- |
| [Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/)                    | WinUI 3 界面框架与窗口能力                   |
| [CommunityToolkit.WinUI.Controls.SettingsControls](https://github.com/CommunityToolkit/Windows) | `SettingsCard` 等原生风格设置控件            |
| [WebView2](https://learn.microsoft.com/microsoft-edge/webview2/)                                | 应用内网页显示（函数图像网页版、Markdown 预览等，可选运行时） |
| [Markdig](https://github.com/xoofx/markdig)                                                     | Markdown 解析                         |
| [QRCoder](https://github.com/codebude/QRCoder)                                                  | 二维码生成（QR 局域网传输）                     |
| [Yarp.ReverseProxy](https://github.com/dotnet/yarp) + ASP.NET Core 运行时                          | GitHub 本地加速的本机反向代理                  |
| [`System.Management`](https://learn.microsoft.com/dotnet/api/system.management)                 | WMI 查询（系统信息、硬件与进程信息）                |

### 目录结构

```
Core/          配置、路径、URL 守卫、缓存与内容读取等基础能力
Data/          软件、工具、侧边栏模块、公告等数据模型
Services/      设置存储、内容同步、更新与回滚、文档库、Hub AI、系统维护等业务（含 Docs / HubAi / Overlay / Updating 等子目录）
Shared/        更新选包、回滚、运行库探测等与启动壳共用的逻辑
Pages/         主窗口内的页面：首页、软件下载、工具页、设置等
Views/         独立窗口与小工具：截屏贴图、侧边栏、教室喊话、Markdown 等
Controls/      通用控件
Bootstrapper/  启动壳（.NET Framework 4.8）
Web/           注入脚本
WebTools/      函数图像、Markdown 预览等内嵌前端资源
installer/     Inno Setup 脚本与语言文件
tools/         构建签名、发版脚本、离线质量检查、打包测试等开发工具
scripts/       文档投稿整理与校验脚本（供 GitHub Actions 调用）
docs/          开发交接、更改交接书、质量基线等文档
公告/          客户端公告 JSON（文件名须与版本号精确一致）
```

### 本地构建

**环境要求**：Visual Studio 2022 或更新版本（含 .NET 10 SDK 与 Windows App SDK 组件）；编译安装包需要 Inno Setup 6。

```powershell
# 调试构建
dotnet build ClassSoftwareHub.Desktop.csproj -c Debug

# 运行（默认产物位置）
.\bin\Debug\net10.0-windows10.0.26100.0\win-x64\ClassSoftwareHub.exe
```

- 完整构建、构建签名、双轨安装包与发版流程见 [BUILDING.md](BUILDING.md)。
- 版本号格式为 `dv主.功能.补丁[-insider架构.迭代]`，改动时须四处一致：`Core/ShellConfig.cs` 的 `ShellVersion`、`csproj` 的 `Version` 与 `InformationalVersion`、`installer/ClassSoftwareHub.iss` 的 `DesktopVersion`、git tag。
- 发版顺序：提交版本号 → 推送 `main` → 打轻量 tag → 运行 `tools/publish-release.mjs` 创建 Release 并上传资产。
- 官方安装包带构建签名（`tools/build-stamp.mjs`，密钥不入库）；自行构建的包不带签名也可正常使用，服务端会将其视为社区版。

### 质量检查

仓库自带离线质量检查工程 `tools/quality-checks`：只链接产品源文件、不引 NuGet 测试框架，覆盖功能开关规则、URL 守卫、LRU 缓存、更新选包与回滚规则、灵动岛锚点等关键路径（共 142 项）：

```powershell
cd tools\quality-checks
dotnet run -c Release
```

退出码为 0 即全部通过。

GitHub Actions 内置以下工作流：手动触发的「打包安装包」（产出双轨安装包 artifact，不改版本号、不发 Release），以及「校验文档库」「整理文档投稿」两个文档流水线。

### 参与贡献

- 提交 Pull Request 前请先阅读 [AGENTS.md](AGENTS.md)。其中规定了界面必须使用 WinUI 3 原生控件、文案使用书面语、卡片与页面骨架、侧边栏与导航结构等硬性约束，违反会导致返工。
- 代码结构与设计取舍可参考 [开发交接](docs/开发交接-2026-12-14.md)、[更改交接书](docs/更改交接书-2026-12-24.md)、[质量基线](docs/质量基线-2026-12-19.md)；更新文档写法见 [更新文档模板](docs/更新文档模板.md)。
- 提交 Issue 时请写明系统版本与复现步骤；功能建议与使用问题可在同一处提交。

### 相关仓库

| 仓库 | 说明 |
| --- | --- |
| [ClassSoftwareHub](https://github.com/c1201y/ClassSoftwareHub) | 站点与网页版源码，同时存放软件清单等站点数据 |
| [ClassSoftwareHub-windows7](https://github.com/c1201y/ClassSoftwareHub-windows7) | Windows 7 移植版（Avalonia），由椰汁维护，与本仓库改动不互通 |
| [ClassSoftwareHub-OfficialWebsite-Preview](https://github.com/Tiny-Nick/ClassSoftwareHub-OfficialWebsite-Preview) | ClassSoftwareHub 官网源码（预览仓库） |
| [ClassSoftwareHubCrossPlatformEdition](https://github.com/HelloCHLdev/ClassSoftwareHubCrossPlatformEdition) | 跨平台桌面版（实验性），由 HelloCHLdev 维护 |

## 致谢

感谢以下老师与同学对本项目的支持（详见[官网鸣谢](https://tiny-nick.github.io/ClassSoftwareHub-OfficialWebsite-Preview/#/)）：

### 开发团队

| 成员 | 贡献 |
| --- | --- |
| <a href="https://github.com/Tiny-Nick"><img src="https://avatars.githubusercontent.com/u/295489102?v=4&s=48" width="24" height="24" alt="Tiny-Nick" /> Tiny-Nick</a> | 前期网站制作，现在致力于 Windows 桌面端开发 |
| <a href="https://github.com/c1201y"><img src="https://avatars.githubusercontent.com/u/264530092?v=4&s=48" width="24" height="24" alt="椰汁" /> 椰汁</a> | 提供网站搭建和现网站维护更新，同时负责 Win7 桌面端、安卓端开发 |
| <a href="https://github.com/HelloCHLdev"><img src="https://avatars.githubusercontent.com/u/175551913?v=4&s=48" width="24" height="24" alt="HelloCHLdev" /> HelloCHLdev</a> | 现致力于 Linux（跨平台）平台桌面端应用的开发 |
| <a href="https://github.com/pang-zhengyang"><img src="https://avatars.githubusercontent.com/u/208956954?v=4&s=48" width="24" height="24" alt="凭舟吟" /> 凭舟吟</a> | 网页维护者，并提供 GitHub 下载与全站加速节点、OSS 存储、服务器和 cn 域名等服务 |
| <a href="https://github.com/Babala745"><img src="https://avatars.githubusercontent.com/u/218321316?v=4&s=48" width="24" height="24" alt="Babala745" /> Babala745</a> | 各版本安全测试与漏洞查找；桌面版的 GitHub 本地加速、灵动岛与悬浮按钮、投稿上传反馈等功能 |
| <a href="https://github.com/QuitEgg"><img src="https://avatars.githubusercontent.com/u/348807324?v=4&s=48" width="24" height="24" alt="QuitEgg" /> QuitEgg</a> | 辅助 ClassSoftwareHub 不同领域开发 |
| <a href="https://github.com/kkt446"><img src="https://avatars.githubusercontent.com/u/340929798?v=4&s=48" width="24" height="24" alt="kkt446" /> kkt446</a> | 参与 Win7 桌面端开发：工具移植、侧边布局与窗口置顶等改进 |

### 赞助人员

| 成员 | 贡献 |
| --- | --- |
| [开心的阿罗娜（热心 QQ 群友）](https://ifdian.net/a/TinyNickCSHub?tab=home) | 赞助桌面端开发 |
| [远方有猿](https://ifdian.net/a/TinyNickCSHub?tab=home) | 赞助桌面端开发以及服务器建设 |
| Xr080606 | 赞助桌面端开发以及服务器建设 |
| 粥 | 赞助桌面端开发以及服务器建设 |
| <a href="https://github.com/Babala745"><img src="https://avatars.githubusercontent.com/u/218321316?v=4&s=48" width="24" height="24" alt="Babala745" /> Babala745</a> | 赞助桌面端开发以及服务器建设 |
| [林竹海寒](https://space.bilibili.com/294687254) | ClassSoftwareHub 看板娘设计者 |

感谢所有在 Issue 与 QQ 群中反馈问题、提出建议的用户。

## 开源支持

感谢 100millionseek 为本项目提供开源支持。

## 许可证

本项目基于 [GNU General Public License v3.0](LICENSE.txt) 获得许可。

## Stars 历史

[![Star 历史](https://starchart.cc/c1201y/ClassSoftwareHub-Desktop.svg?variant=adaptive)](https://starchart.cc/c1201y/ClassSoftwareHub-Desktop)

<div align="center">

如果这个项目对您有帮助，请点亮 Star ⭐

</div>
