# ClassSoftwareHub · 桌面版

![Banner](Assets/dv1.2.png)

[![Stars](https://img.shields.io/github/stars/c1201y/ClassSoftwareHub-Desktop?label=Stars)](https://github.com/c1201y/ClassSoftwareHub-Desktop)
[![正式版 Release](https://img.shields.io/github/v/release/c1201y/ClassSoftwareHub-Desktop?style=flat-square&color=%233fb950&label=正式版)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)
[![测试版 Release](https://img.shields.io/github/v/release/c1201y/ClassSoftwareHub-Desktop?include_prereleases&style=flat-square&label=测试版)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/)
[![下载量](https://img.shields.io/github/downloads/c1201y/ClassSoftwareHub-Desktop/total?style=social&label=下载量&logo=github)](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)

![.NET 版本](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
![Windows](https://img.shields.io/badge/Windows-10%201809%2B-0078D6?style=flat-square&logo=windows)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](LICENSE.txt)

ClassSoftwareHub 桌面版是一款面向班级电教委员与机房维护场景的 Windows 客户端，将软件下载、课堂工具、系统维护与常用操作汇集在同一窗口。界面基于 WinUI 3 原生控件构建，遵循 Windows 系统观感。

#### [🌐 官方网站](https://www.classsoftwarehub.cn/) | [🚀 软件下载](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest) | [📚 帮助文档](https://docs.classsoftwarehub.cn/) | [💬 提交反馈](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues)

#### 站点入口：[ClassSoftwareHub 网站](https://classsoftwarehub.cn/) · [备用域名](https://classsoftwarehub.us.ci) ｜ 相关项目：[网页版源码](https://github.com/c1201y/ClassSoftwareHub) · [Windows 7 移植版](https://github.com/c1201y/ClassSoftwareHub-windows7)

## 功能

> [!TIP]
>
> 您可以查看 [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/) 了解功能细节与使用方法。

### 软件获取

- [x] 按分类浏览或按名称检索软件清单，详情页展示简介、版本、体积、系统要求与多个下载来源
- [x] 下载、安装与清理进度统一在「任务进行」页展示，离开页面不中断
- [x] 按步骤提交软件，支持从 GitHub 仓库自动读取信息，审核通过后进入清单
- [x] GitHub 本地加速，提供软件加速与全局加速两种模式，退出时自动还原（需在「设置 → 功能开关 → Mercury 前瞻功能」中开启「本地反代」）

### 课堂工具

- [x] 随机抽号：按学号范围或班级名单抽取，支持一次抽多个、抽过不重复与随机分组，并保留抽号记录
- [x] 课堂计时器：计时显示到毫秒，可添加多个时间标记，设置项与操作区并列排布
- [x] 全屏时钟：按屏幕比例预览外观，可自定义背景图与蒙版
- [x] 函数图像：支持显函数、隐函数、不等式、极坐标与参数方程，以及平行线、垂线与切线作图
- [x] 方程求解与化学方程式配平
- [x] 教室喊话：向同一配对码的设备发送通知，可将内容固定为桌面便签，并保留喊话记录
- [x] PowerPoint 触控优化：放映时轻点翻页、上下滑动切换页面、长按弹出放映菜单

### 系统维护

- [x] 磁盘空间：按占用面积展示目录结构，逐层下钻并查看占用列表
- [x] 系统修复、系统优化与系统功能：集中提供常用修复命令、整机设置与系统开关
- [x] 虚拟内存与 AppData 管理：按驱动器调整分页文件大小，按占用排序列出可安全清理的缓存目录
- [x] 幽灵文件清理与文件哈希校验：清理无法删除的残留条目，拖入文件即得 MD5、SHA-1、SHA-256 与 SHA-512 并与官方校验值比对
- [x] 自动关机：按星期设定关机时间点，支持延迟关机与系统原生滑动关机
- [x] 白板专杀与程序专杀：按时间点结束希沃白板 5 或指定程序的后台驻留进程
- [x] U 盘工具：插入 U 盘时显示设备容量与最近 30 天的文档，可直接打开文件或安全弹出
- [x] .NET 环境：查看本机已安装的 .NET 运行时与相关组件

### 效率与助手

- [x] 查阅单词：自适应分栏，支持输入类型判断、词典源优先级、收藏夹（默认夹与两级自建夹）与按日期分组的历史时间线，另有单列版快速查词浮窗
- [x] Markdown 写作：所见即所得编辑，支持源码模式、大纲、查找替换、演示播放，可导出 HTML、PDF 与纯文本
- [x] QR 局域网传输：把链接或本机文件生成二维码，同一局域网内扫码即可打开或下载
- [x] 图片取色与文件快搜：提取图片配色并单击复制色值；按文件名即时搜索本机文件
- [x] 截屏贴图与自由视角：框选标注、复制、保存或钉图；将当前画面抓成可缩放的全屏视图
- [x] 文档库与 Hub AI：检索电脑优化与使用技巧图文教程；Hub AI 就本机情况与程序功能提供只读建议（需在「设置 → Hub AI」中配置模型服务）

### 桌面与界面

- [x] 侧边栏与快捷应用：可贴靠屏幕任意一边，模块清单与顺序在「侧边布局」中调整
- [x] 灵动岛与悬浮按钮、新版主页（需在「Mercury 前瞻功能」中开启）
- [x] 磨砂玻璃、启动画面开关与关闭窗口收进托盘
- [x] 全站搜索（`Ctrl + K`）、初次配置向导与独立更新日志窗口
- [x] 关于页集成反馈中心、更新日志、链接测速、授权与条款

## 开始使用

**请确保设备满足以下要求：**

- Windows 10 1809（Build 17763）或更高版本，64 位
- 安装包自带所需运行库，无需另行安装
- 安装包不附带软件清单，首次启动需联网获取
- WebView2 运行时为可选组件，仅在应用内显示网页时用到；缺少时不影响主要功能，安装向导会提供安装指引

> [!IMPORTANT]
>
> 详细安装说明请参阅 [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/)。
>
> Windows 8.1 及更早系统请使用 [Windows 7 移植版](https://github.com/c1201y/ClassSoftwareHub-windows7)。

对于普通用户，可以在以下渠道下载，请根据自身网络环境选择：

- [**GitHub Releases（推荐）**](https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest)
- [ClassSoftwareHub 网站](https://classsoftwarehub.cn/)
- [备用域名](https://classsoftwarehub.us.ci)

## 更新

程序自行检查新版本，并提供两条更新通道：

- **稳定通道**：仅接收正式发布的版本。
- **Insider 通道**：新功能先在预览通道提供，稳定性略低于正式版本。

更新不会强制进行。检测到新版本时先询问，可选择立即更新、后台下载或稍后处理；也可设为下载完成后自动安装。需要回退时，可在「设置 → 更新」中用本地留存的安装包装回较早版本。

## 获取帮助＆加入社区

您可以访问以下页面**获取帮助**：

- [ClassSoftwareHub 帮助文档](https://docs.classsoftwarehub.cn/)
- [ClassSoftwareHub 网站](https://classsoftwarehub.cn/)

[![GitHub Issues](https://img.shields.io/github/issues-search/c1201y/ClassSoftwareHub-Desktop?query=is%3Aopen&style=flat-square&logo=github&label=Issues&color=%233fb950)](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues)

如果您确定遇到的问题是 **Bug**，或要提出一项**新功能**，请[提交 Issue](https://github.com/c1201y/ClassSoftwareHub-Desktop/issues/new/choose)，并附上系统版本与复现步骤。如果这个项目对您有帮助，欢迎在 [爱发电](https://ifdian.net/a/TinyNickCSHub) 支持作者。

## 开发

本项目基于 .NET 10 与 Windows App SDK（WinUI 3）开发，使用 Visual Studio 2022 或更新版本即可本地编译。要在本地构建与打包，请参考 [BUILDING.md](BUILDING.md)；欢迎通过 [Pull Request](https://github.com/c1201y/ClassSoftwareHub-Desktop/pulls) 参与改进。

## 许可证

本项目基于 [GNU General Public License v3.0](LICENSE.txt) 获得许可。

如果这个项目对您有帮助，请点亮 Star ⭐
