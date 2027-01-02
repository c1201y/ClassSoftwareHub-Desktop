# 模块索引

覆盖 623 个产品 C# 和 XAML 文件，分为 40 组。先按功能查入口，再按编号查[关联验收](CHANGE_IMPACT.md)。工具注册见 [ToolCatalog](../Data/ToolDef.cs)，导航见 [NavigateTagCore](../Pages/ShellPage.xaml.cs)。其他构建、网页与发布入口见[接手导航](START_HERE.md)。

下表按类型标识符静态匹配，仅列跨模块线索。同名、分部类可能多报，反射、字符串路由、绑定和条件编译可能漏报。查具体方法时同时搜 XAML 事件、工具 Id 与设置键。由 tools/source-audit 生成，请勿手改。

<table class="mica-table"><tbody><tr><th>编号</th><th>功能</th><th>首查文件</th><th style="text-align:right">文件数</th></tr><tr><td>M01</td><td>查词与翻译</td><td>Pages/DictionaryPage.xaml.cs</td><td style="text-align:right">19</td></tr><tr><td>M02</td><td>日志与崩溃</td><td>Services/LogReader.cs</td><td style="text-align:right">17</td></tr><tr><td>M03</td><td>投稿与预览</td><td>Views/SubmitWindow.xaml.cs</td><td style="text-align:right">23</td></tr><tr><td>M04</td><td>软件与下载</td><td>Pages/SoftwarePage.xaml.cs</td><td style="text-align:right">24</td></tr><tr><td>M05</td><td>公告与首页</td><td>Pages/WelcomePage.xaml.cs</td><td style="text-align:right">11</td></tr><tr><td>M06</td><td>导航与搜索</td><td>Pages/ShellPage.xaml.cs</td><td style="text-align:right">10</td></tr><tr><td>M07</td><td>工具宿主</td><td>Data/ToolDef.cs</td><td style="text-align:right">16</td></tr><tr><td>M08</td><td>侧栏与固定项</td><td>Views/ToolSidebarWindow.Layout.cs</td><td style="text-align:right">37</td></tr><tr><td>M09</td><td>抽号与名单</td><td>Core/NumberDraw.cs</td><td style="text-align:right">18</td></tr><tr><td>M10</td><td>时钟与计时</td><td>Pages/Tools/TimerToolPage.xaml.cs</td><td style="text-align:right">19</td></tr><tr><td>M11</td><td>课堂喊话</td><td>Pages/Tools/AnnouncePage.xaml.cs</td><td style="text-align:right">14</td></tr><tr><td>M12</td><td>函数图像</td><td>Pages/FunctionPlotPage.xaml.cs</td><td style="text-align:right">7</td></tr><tr><td>M13</td><td>方程与数学</td><td>Pages/Tools/EquationPage.xaml.cs</td><td style="text-align:right">10</td></tr><tr><td>M14</td><td>化学配平</td><td>Pages/Tools/ChemistryPage.xaml.cs</td><td style="text-align:right">7</td></tr><tr><td>M15</td><td>哈希校验</td><td>Pages/Tools/EncodingToolPage.xaml.cs</td><td style="text-align:right">5</td></tr><tr><td>M16</td><td>取色与图标</td><td>Pages/Tools/ImageColorToolPage.xaml.cs</td><td style="text-align:right">10</td></tr><tr><td>M17</td><td>二维码与文件分享</td><td>Pages/Tools/QrCodeToolPage.xaml.cs</td><td style="text-align:right">8</td></tr><tr><td>M18</td><td>查找与磁盘</td><td>Pages/Tools/DiskMapPage.xaml.cs</td><td style="text-align:right">8</td></tr><tr><td>M19</td><td>文档库</td><td>Pages/DocLibraryPage.xaml.cs</td><td style="text-align:right">17</td></tr><tr><td>M20</td><td>Markdown与演示</td><td>Views/Markdown/MicaEditorWindow.xaml.cs</td><td style="text-align:right">8</td></tr><tr><td>M21</td><td>AI顾问</td><td>Pages/HubAiPage.xaml.cs</td><td style="text-align:right">27</td></tr><tr><td>M22</td><td>反馈</td><td>Pages/FeedbackPage.xaml.cs</td><td style="text-align:right">11</td></tr><tr><td>M23</td><td>设置与迁移</td><td>Services/SettingsStore.cs</td><td style="text-align:right">19</td></tr><tr><td>M24</td><td>首次引导</td><td>Views/Oobe/OobeSession.cs</td><td style="text-align:right">31</td></tr><tr><td>M25</td><td>启动与托盘</td><td>App.xaml.cs</td><td style="text-align:right">18</td></tr><tr><td>M26</td><td>升级与运行库</td><td>Services/Updating/UpdateFlow.cs</td><td style="text-align:right">33</td></tr><tr><td>M27</td><td>代理与恢复</td><td>Services/LocalProxy/NetworkRecovery.cs</td><td style="text-align:right">26</td></tr><tr><td>M28</td><td>设备身份与协议</td><td>Shared/SharedHost.cs</td><td style="text-align:right">22</td></tr><tr><td>M29</td><td>U盘与弹窗</td><td>Services/Usb/UsbDeviceService.cs</td><td style="text-align:right">20</td></tr><tr><td>M30</td><td>PPT触控</td><td>Pages/PptTouchPage.xaml.cs</td><td style="text-align:right">10</td></tr><tr><td>M31</td><td>截图与贴图</td><td>Views/SnipOverlayWindow.xaml.cs</td><td style="text-align:right">14</td></tr><tr><td>M32</td><td>声音与亮度</td><td>Views/VolumeWindow.xaml.cs</td><td style="text-align:right">9</td></tr><tr><td>M33</td><td>自动关机</td><td>Pages/AutoShutdownPage.xaml.cs</td><td style="text-align:right">3</td></tr><tr><td>M34</td><td>进程与白板守护</td><td>Pages/ProcessGuardPage.xaml.cs</td><td style="text-align:right">6</td></tr><tr><td>M35</td><td>系统功能与优化</td><td>Pages/SystemFeaturesPage.xaml.cs</td><td style="text-align:right">17</td></tr><tr><td>M36</td><td>诊断与修复</td><td>Pages/SystemRepairPage.xaml.cs</td><td style="text-align:right">15</td></tr><tr><td>M37</td><td>卸载与清理</td><td>Pages/UninstallPage.xaml.cs</td><td style="text-align:right">20</td></tr><tr><td>M38</td><td>主题与窗口</td><td>Services/ThemeHost.cs</td><td style="text-align:right">20</td></tr><tr><td>M39</td><td>关于与法律</td><td>Pages/AboutPage.xaml.cs</td><td style="text-align:right">10</td></tr><tr><td>M40</td><td>资源与内存</td><td>Services/MemoryTrimmer.cs</td><td style="text-align:right">4</td></tr></tbody></table>

## M01

**查词与翻译**　双入口切模式，连续查词后关浮窗，核对历史和复制内容

入口与实现

[Controls/LookupFeedback.cs](../Controls/LookupFeedback.cs)、[Core/Dictionary/DictEntry.cs](../Core/Dictionary/DictEntry.cs)、[Core/Dictionary/DictionaryFavorites.cs](../Core/Dictionary/DictionaryFavorites.cs)、[Core/Dictionary/LexiconFormat.cs](../Core/Dictionary/LexiconFormat.cs)、[Core/Dictionary/LookupRules.cs](../Core/Dictionary/LookupRules.cs)、[Core/Dictionary/TranslationResult.cs](../Core/Dictionary/TranslationResult.cs)、[Pages/DictionaryPage.xaml](../Pages/DictionaryPage.xaml)、[Pages/DictionaryPage.xaml.cs](../Pages/DictionaryPage.xaml.cs)、[Services/Dictionary/DictionaryService.cs](../Services/Dictionary/DictionaryService.cs)、[Services/Dictionary/LocalLexicon.cs](../Services/Dictionary/LocalLexicon.cs)、[Services/Dictionary/OnlineDictionary.cs](../Services/Dictionary/OnlineDictionary.cs)、[Services/Dictionary/Pronunciation.cs](../Services/Dictionary/Pronunciation.cs)、[Services/Dictionary/TranslationService.cs](../Services/Dictionary/TranslationService.cs)、[Views/DictionaryFolderDialog.xaml](../Views/DictionaryFolderDialog.xaml)、[Views/DictionaryFolderDialog.xaml.cs](../Views/DictionaryFolderDialog.xaml.cs)、[Views/DictionaryTimelineDialog.xaml](../Views/DictionaryTimelineDialog.xaml)、[Views/DictionaryTimelineDialog.xaml.cs](../Views/DictionaryTimelineDialog.xaml.cs)、[Views/QuickLookupWindow.xaml](../Views/QuickLookupWindow.xaml)、[Views/QuickLookupWindow.xaml.cs](../Views/QuickLookupWindow.xaml.cs)

引用本组的模块　[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M14 化学配平](#m14)、[M18 查找与磁盘](#m18)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M32 声音与亮度](#m32)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M02

**日志与崩溃**　同一会话双窗过滤，追加、整行字节边界、CRLF 截断与长堆栈后核对行数，关闭后停止跟随

入口与实现

[Controls/LevelChipBar.cs](../Controls/LevelChipBar.cs)、[Controls/LogBrushes.cs](../Controls/LogBrushes.cs)、[Controls/LogListBehavior.cs](../Controls/LogListBehavior.cs)、[Core/AppLog.cs](../Core/AppLog.cs)、[Core/CrashReporter.cs](../Core/CrashReporter.cs)、[Core/LogLevel.cs](../Core/LogLevel.cs)、[Core/PerfLog.cs](../Core/PerfLog.cs)、[Pages/LogViewerPage.xaml](../Pages/LogViewerPage.xaml)、[Pages/LogViewerPage.xaml.cs](../Pages/LogViewerPage.xaml.cs)、[Services/LogArchive.cs](../Services/LogArchive.cs)、[Services/LogBrowser.cs](../Services/LogBrowser.cs)、[Services/LogHome.cs](../Services/LogHome.cs)、[Services/LogReader.cs](../Services/LogReader.cs)、[Views/LocalLogsDialog.xaml](../Views/LocalLogsDialog.xaml)、[Views/LocalLogsDialog.xaml.cs](../Views/LocalLogsDialog.xaml.cs)、[Views/LogDetailWindow.xaml](../Views/LogDetailWindow.xaml)、[Views/LogDetailWindow.xaml.cs](../Views/LogDetailWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

本组引用的模块　[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M18 查找与磁盘](#m18)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M03

**投稿与预览**　旧深链、命令行和软件页均打开向导，核对导出，测试预览图超限与伪造文件，测试端布尔拒绝、HTTP 异常后保留草稿且不重复发送

入口与实现

[Core/SubmissionRules.cs](../Core/SubmissionRules.cs)、[Services/SubmissionTransport.cs](../Services/SubmissionTransport.cs)、[Shared/Net/OssUpload.cs](../Shared/Net/OssUpload.cs)、[Shared/Net/PreviewImageProbe.cs](../Shared/Net/PreviewImageProbe.cs)、[Shared/Net/SubmitClient.cs](../Shared/Net/SubmitClient.cs)、[Shared/Net/SubmitEndpoint.cs](../Shared/Net/SubmitEndpoint.cs)、[Views/Submit/Steps/SubmitExtraPage.xaml](../Views/Submit/Steps/SubmitExtraPage.xaml)、[Views/Submit/Steps/SubmitExtraPage.xaml.cs](../Views/Submit/Steps/SubmitExtraPage.xaml.cs)、[Views/Submit/Steps/SubmitInfoPage.xaml](../Views/Submit/Steps/SubmitInfoPage.xaml)、[Views/Submit/Steps/SubmitInfoPage.xaml.cs](../Views/Submit/Steps/SubmitInfoPage.xaml.cs)、[Views/Submit/Steps/SubmitPackagePage.xaml](../Views/Submit/Steps/SubmitPackagePage.xaml)、[Views/Submit/Steps/SubmitPackagePage.xaml.cs](../Views/Submit/Steps/SubmitPackagePage.xaml.cs)、[Views/Submit/Steps/SubmitReviewPage.xaml](../Views/Submit/Steps/SubmitReviewPage.xaml)、[Views/Submit/Steps/SubmitReviewPage.xaml.cs](../Views/Submit/Steps/SubmitReviewPage.xaml.cs)、[Views/Submit/Steps/SubmitStartPage.xaml](../Views/Submit/Steps/SubmitStartPage.xaml)、[Views/Submit/Steps/SubmitStartPage.xaml.cs](../Views/Submit/Steps/SubmitStartPage.xaml.cs)、[Views/Submit/SubmitDraft.cs](../Views/Submit/SubmitDraft.cs)、[Views/Submit/SubmitSession.cs](../Views/Submit/SubmitSession.cs)、[Views/Submit/SubmitWizardWindow.xaml](../Views/Submit/SubmitWizardWindow.xaml)、[Views/Submit/SubmitWizardWindow.xaml.cs](../Views/Submit/SubmitWizardWindow.xaml.cs)、[Views/Submit/UploadFeedback.cs](../Views/Submit/UploadFeedback.cs)、[Views/SubmitWindow.xaml](../Views/SubmitWindow.xaml)、[Views/SubmitWindow.xaml.cs](../Views/SubmitWindow.xaml.cs)

引用本组的模块　[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M38 主题与窗口](#m38)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)

## M04

**软件与下载**　首次联网加载，取消后重试下载，换图只刷新受影响的 URL，核对详情与安装入口、同名解压与失败保留源文件

入口与实现

[Controls/AppCategoryLook.cs](../Controls/AppCategoryLook.cs)、[Core/ContentStore.cs](../Core/ContentStore.cs)、[Core/StoreLink.cs](../Core/StoreLink.cs)、[Data/DownloadLinkKind.cs](../Data/DownloadLinkKind.cs)、[Data/SoftwareApp.cs](../Data/SoftwareApp.cs)、[Pages/DetailPage.xaml](../Pages/DetailPage.xaml)、[Pages/DetailPage.xaml.cs](../Pages/DetailPage.xaml.cs)、[Pages/DownloadsPage.xaml](../Pages/DownloadsPage.xaml)、[Pages/DownloadsPage.xaml.cs](../Pages/DownloadsPage.xaml.cs)、[Pages/SoftwarePage.xaml](../Pages/SoftwarePage.xaml)、[Pages/SoftwarePage.xaml.cs](../Pages/SoftwarePage.xaml.cs)、[Services/ContentIcons.cs](../Services/ContentIcons.cs)、[Services/DownloadManager.cs](../Services/DownloadManager.cs)、[Services/NewlyAddedService.cs](../Services/NewlyAddedService.cs)、[Services/PackageKind.cs](../Services/PackageKind.cs)、[Services/PackageRunner.cs](../Services/PackageRunner.cs)、[Services/SoftwareSlug.cs](../Services/SoftwareSlug.cs)、[Shared/Net/ContentUpdater.cs](../Shared/Net/ContentUpdater.cs)、[Shared/Net/DownloadService.cs](../Shared/Net/DownloadService.cs)、[Shared/Net/OssDownloadRef.cs](../Shared/Net/OssDownloadRef.cs)、[Views/ContentInfoDialog.xaml](../Views/ContentInfoDialog.xaml)、[Views/ContentInfoDialog.xaml.cs](../Views/ContentInfoDialog.xaml.cs)、[Views/DownloadFolderDialog.xaml](../Views/DownloadFolderDialog.xaml)、[Views/DownloadFolderDialog.xaml.cs](../Views/DownloadFolderDialog.xaml.cs)

引用本组的模块　[M03 投稿与预览](#m03)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M19 文档库](#m19)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M32 声音与亮度](#m32)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M05

**公告与首页**　两版首页分别断网重开，验证公告回退和卡片导航

入口与实现

[Controls/EchoCaveCard.xaml](../Controls/EchoCaveCard.xaml)、[Controls/EchoCaveCard.xaml.cs](../Controls/EchoCaveCard.xaml.cs)、[Core/QuickLinks.cs](../Core/QuickLinks.cs)、[Data/Notice.cs](../Data/Notice.cs)、[Pages/WelcomePage.xaml](../Pages/WelcomePage.xaml)、[Pages/WelcomePage.xaml.cs](../Pages/WelcomePage.xaml.cs)、[Pages/WelcomePageV2.xaml](../Pages/WelcomePageV2.xaml)、[Pages/WelcomePageV2.xaml.cs](../Pages/WelcomePageV2.xaml.cs)、[Services/QuickLinkIconLoader.cs](../Services/QuickLinkIconLoader.cs)、[Shared/Net/EchoCaveService.cs](../Shared/Net/EchoCaveService.cs)、[Shared/Net/NoticeFeed.cs](../Shared/Net/NoticeFeed.cs)

引用本组的模块　[M06 导航与搜索](#m06)、[M23 设置与迁移](#m23)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M31 截图与贴图](#m31)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

## M06

**导航与搜索**　搜索和深链进入同一页，后退后选中项一致

入口与实现

[Core/AppUri.cs](../Core/AppUri.cs)、[Core/PinyinTable.cs](../Core/PinyinTable.cs)、[Core/SearchIndexText.cs](../Core/SearchIndexText.cs)、[Core/ShellConfig.cs](../Core/ShellConfig.cs)、[Core/StableRank.cs](../Core/StableRank.cs)、[Data/NavLayout.cs](../Data/NavLayout.cs)、[Data/NavTransitions.cs](../Data/NavTransitions.cs)、[Data/SearchIndex.cs](../Data/SearchIndex.cs)、[Pages/ShellPage.xaml](../Pages/ShellPage.xaml)、[Pages/ShellPage.xaml.cs](../Pages/ShellPage.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M11 课堂喊话](#m11)、[M16 取色与图标](#m16)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

本组引用的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

## M07

**工具宿主**　工具列表、深链、浮窗分别打开，隐藏项不入搜索，前瞻关闭走回退

入口与实现

[Data/ToolDef.cs](../Data/ToolDef.cs)、[MainWindow.Web.cs](../MainWindow.Web.cs)、[Pages/ToolHostPage.xaml](../Pages/ToolHostPage.xaml)、[Pages/ToolHostPage.xaml.cs](../Pages/ToolHostPage.xaml.cs)、[Pages/ToolsPage.xaml](../Pages/ToolsPage.xaml)、[Pages/ToolsPage.xaml.cs](../Pages/ToolsPage.xaml.cs)、[Services/ToolCarrier.cs](../Services/ToolCarrier.cs)、[Services/WebViewMemory.cs](../Services/WebViewMemory.cs)、[Services/WebViewRuntimeService.cs](../Services/WebViewRuntimeService.cs)、[Views/Picker/AppPickerDialog.xaml](../Views/Picker/AppPickerDialog.xaml)、[Views/Picker/AppPickerDialog.xaml.cs](../Views/Picker/AppPickerDialog.xaml.cs)、[Views/SubjectToolsWindow.xaml](../Views/SubjectToolsWindow.xaml)、[Views/SubjectToolsWindow.xaml.cs](../Views/SubjectToolsWindow.xaml.cs)、[Views/ToolPaletteWindow.Window.cs](../Views/ToolPaletteWindow.Window.cs)、[Views/ToolPaletteWindow.xaml](../Views/ToolPaletteWindow.xaml)、[Views/ToolPaletteWindow.xaml.cs](../Views/ToolPaletteWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M33 自动关机](#m33)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M20 Markdown与演示](#m20)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M08

**侧栏与固定项**　双侧换边后重启，跨屏拖动中离页，核对固定项、快捷键与拖影清除

入口与实现

[Core/SidebarGeometry.cs](../Core/SidebarGeometry.cs)、[Data/SidebarModule.cs](../Data/SidebarModule.cs)、[MainWindow.Hotkeys.cs](../MainWindow.Hotkeys.cs)、[Pages/SidebarAppsPage.xaml](../Pages/SidebarAppsPage.xaml)、[Pages/SidebarAppsPage.xaml.cs](../Pages/SidebarAppsPage.xaml.cs)、[Pages/SidebarLayoutPage.xaml](../Pages/SidebarLayoutPage.xaml)、[Pages/SidebarLayoutPage.xaml.cs](../Pages/SidebarLayoutPage.xaml.cs)、[Pages/SidebarLibraryPage.Drag.cs](../Pages/SidebarLibraryPage.Drag.cs)、[Pages/SidebarLibraryPage.Ghost.cs](../Pages/SidebarLibraryPage.Ghost.cs)、[Pages/SidebarLibraryPage.xaml](../Pages/SidebarLibraryPage.xaml)、[Pages/SidebarLibraryPage.xaml.cs](../Pages/SidebarLibraryPage.xaml.cs)、[Pages/SidebarLookPage.xaml](../Pages/SidebarLookPage.xaml)、[Pages/SidebarLookPage.xaml.cs](../Pages/SidebarLookPage.xaml.cs)、[Pages/SidebarToolsPage.xaml](../Pages/SidebarToolsPage.xaml)、[Pages/SidebarToolsPage.xaml.cs](../Pages/SidebarToolsPage.xaml.cs)、[Services/HotkeyService.cs](../Services/HotkeyService.cs)、[Services/InteractionRules.cs](../Services/InteractionRules.cs)、[Services/Overlay/IslandAnchors.cs](../Services/Overlay/IslandAnchors.cs)、[Services/Overlay/LongPressGate.cs](../Services/Overlay/LongPressGate.cs)、[Services/Overlay/OverlayArbiter.cs](../Services/Overlay/OverlayArbiter.cs)、[Services/Overlay/OverlayEntries.cs](../Services/Overlay/OverlayEntries.cs)、[Services/Overlay/OverlayMotion.cs](../Services/Overlay/OverlayMotion.cs)、[Services/Overlay/OverlayToolbar.cs](../Services/Overlay/OverlayToolbar.cs)、[Services/Overlay/OverlayWindowHost.cs](../Services/Overlay/OverlayWindowHost.cs)、[Services/PinnedAppLauncher.cs](../Services/PinnedAppLauncher.cs)、[Views/FloatingButtonWindow.xaml](../Views/FloatingButtonWindow.xaml)、[Views/FloatingButtonWindow.xaml.cs](../Views/FloatingButtonWindow.xaml.cs)、[Views/FlyoutChrome.cs](../Views/FlyoutChrome.cs)、[Views/IslandWindow.xaml](../Views/IslandWindow.xaml)、[Views/IslandWindow.xaml.cs](../Views/IslandWindow.xaml.cs)、[Views/ToolSidebarWindow.Drag.cs](../Views/ToolSidebarWindow.Drag.cs)、[Views/ToolSidebarWindow.Layout.cs](../Views/ToolSidebarWindow.Layout.cs)、[Views/ToolSidebarWindow.Modules.cs](../Views/ToolSidebarWindow.Modules.cs)、[Views/ToolSidebarWindow.Motion.cs](../Views/ToolSidebarWindow.Motion.cs)、[Views/ToolSidebarWindow.Popups.cs](../Views/ToolSidebarWindow.Popups.cs)、[Views/ToolSidebarWindow.xaml](../Views/ToolSidebarWindow.xaml)、[Views/ToolSidebarWindow.xaml.cs](../Views/ToolSidebarWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)

本组引用的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M20 Markdown与演示](#m20)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M09

**抽号与名单**　整页与迷你抽号同范围，抽尽再重置，核对历史名单、排除号码及边界

入口与实现

[Core/NumberDraw.cs](../Core/NumberDraw.cs)、[Data/NameRoster.cs](../Data/NameRoster.cs)、[Data/PickNumberConfig.cs](../Data/PickNumberConfig.cs)、[Data/PickNumberHistory.cs](../Data/PickNumberHistory.cs)、[Pages/Tools/PickNumberToolPage.xaml](../Pages/Tools/PickNumberToolPage.xaml)、[Pages/Tools/PickNumberToolPage.xaml.cs](../Pages/Tools/PickNumberToolPage.xaml.cs)、[Views/Palette/MiniPickNumber.xaml](../Views/Palette/MiniPickNumber.xaml)、[Views/Palette/MiniPickNumber.xaml.cs](../Views/Palette/MiniPickNumber.xaml.cs)、[Views/Palette/NumberStepper.xaml](../Views/Palette/NumberStepper.xaml)、[Views/Palette/NumberStepper.xaml.cs](../Views/Palette/NumberStepper.xaml.cs)、[Views/Palette/SpinField.xaml](../Views/Palette/SpinField.xaml)、[Views/Palette/SpinField.xaml.cs](../Views/Palette/SpinField.xaml.cs)、[Views/PickNumberHistoryDialog.xaml](../Views/PickNumberHistoryDialog.xaml)、[Views/PickNumberHistoryDialog.xaml.cs](../Views/PickNumberHistoryDialog.xaml.cs)、[Views/RosterEditorDialog.xaml](../Views/RosterEditorDialog.xaml)、[Views/RosterEditorDialog.xaml.cs](../Views/RosterEditorDialog.xaml.cs)、[Views/RosterSampleDialog.xaml](../Views/RosterSampleDialog.xaml)、[Views/RosterSampleDialog.xaml.cs](../Views/RosterSampleDialog.xaml.cs)

引用本组的模块　[M07 工具宿主](#m07)

本组引用的模块　[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M31 截图与贴图](#m31)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M10

**时钟与计时**　秒表暂停恢复，整页与迷你倒数结束只响一次，核对全屏退出

入口与实现

[Core/ClockPresets.cs](../Core/ClockPresets.cs)、[Core/ClockSettings.cs](../Core/ClockSettings.cs)、[Data/TimePointMatcher.cs](../Data/TimePointMatcher.cs)、[Pages/Tools/ClockToolPage.xaml](../Pages/Tools/ClockToolPage.xaml)、[Pages/Tools/ClockToolPage.xaml.cs](../Pages/Tools/ClockToolPage.xaml.cs)、[Pages/Tools/TimerToolPage.xaml](../Pages/Tools/TimerToolPage.xaml)、[Pages/Tools/TimerToolPage.xaml.cs](../Pages/Tools/TimerToolPage.xaml.cs)、[Services/ClassroomStopwatch.cs](../Services/ClassroomStopwatch.cs)、[Services/ClassroomTimer.cs](../Services/ClassroomTimer.cs)、[Services/TimerAlarm.cs](../Services/TimerAlarm.cs)、[Views/ClockBackdrop.cs](../Views/ClockBackdrop.cs)、[Views/ClockFullscreenWindow.xaml](../Views/ClockFullscreenWindow.xaml)、[Views/ClockFullscreenWindow.xaml.cs](../Views/ClockFullscreenWindow.xaml.cs)、[Views/Palette/MiniClock.xaml](../Views/Palette/MiniClock.xaml)、[Views/Palette/MiniClock.xaml.cs](../Views/Palette/MiniClock.xaml.cs)、[Views/Palette/MiniStopwatch.xaml](../Views/Palette/MiniStopwatch.xaml)、[Views/Palette/MiniStopwatch.xaml.cs](../Views/Palette/MiniStopwatch.xaml.cs)、[Views/Palette/MiniTimer.xaml](../Views/Palette/MiniTimer.xaml)、[Views/Palette/MiniTimer.xaml.cs](../Views/Palette/MiniTimer.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M12 函数图像](#m12)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M31 截图与贴图](#m31)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M11

**课堂喊话**　两个测试端验证配对、拒绝与撤销，重连无重复消息

入口与实现

[Pages/Tools/AnnouncePage.xaml](../Pages/Tools/AnnouncePage.xaml)、[Pages/Tools/AnnouncePage.xaml.cs](../Pages/Tools/AnnouncePage.xaml.cs)、[Pages/Tools/LanPeerItem.cs](../Pages/Tools/LanPeerItem.cs)、[Pages/Tools/SavedPeerItem.cs](../Pages/Tools/SavedPeerItem.cs)、[Services/AnnounceHistory.cs](../Services/AnnounceHistory.cs)、[Services/AnnounceLanService.cs](../Services/AnnounceLanService.cs)、[Services/AnnounceMessage.cs](../Services/AnnounceMessage.cs)、[Services/AnnounceSound.cs](../Services/AnnounceSound.cs)、[Services/AnnounceTrust.cs](../Services/AnnounceTrust.cs)、[Shared/Net/AnnounceService.cs](../Shared/Net/AnnounceService.cs)、[Views/AnnounceStickyWindow.xaml](../Views/AnnounceStickyWindow.xaml)、[Views/AnnounceStickyWindow.xaml.cs](../Views/AnnounceStickyWindow.xaml.cs)、[Views/AnnounceWindow.xaml](../Views/AnnounceWindow.xaml)、[Views/AnnounceWindow.xaml.cs](../Views/AnnounceWindow.xaml.cs)

引用本组的模块　[M06 导航与搜索](#m06)、[M17 二维码与文件分享](#m17)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M17 二维码与文件分享](#m17)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M12

**函数图像**　网页与原生兜底用同一函数，缩放后核对断点与坐标

入口与实现

[Pages/FunctionPlotPage.xaml](../Pages/FunctionPlotPage.xaml)、[Pages/FunctionPlotPage.xaml.cs](../Pages/FunctionPlotPage.xaml.cs)、[Services/ExpressionParser.cs](../Services/ExpressionParser.cs)、[Services/FunctionAnalysis.cs](../Services/FunctionAnalysis.cs)、[Services/FunctionClosedForm.cs](../Services/FunctionClosedForm.cs)、[Services/FunctionExact.cs](../Services/FunctionExact.cs)、[Services/FunctionPlot.cs](../Services/FunctionPlot.cs)

引用本组的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M13 方程与数学](#m13)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M21 AI顾问](#m21)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M31 截图与贴图](#m31)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)

## M13

**方程与数学**　可解、无解和非法表达式各试一次，核对公式渲染

入口与实现

[Pages/Tools/EquationEditor.cs](../Pages/Tools/EquationEditor.cs)、[Pages/Tools/EquationPage.xaml](../Pages/Tools/EquationPage.xaml)、[Pages/Tools/EquationPage.xaml.cs](../Pages/Tools/EquationPage.xaml.cs)、[Services/EquationSolver.cs](../Services/EquationSolver.cs)、[Services/LinearForm.cs](../Services/LinearForm.cs)、[Services/LinearSolver.cs](../Services/LinearSolver.cs)、[Services/MathSolver.cs](../Services/MathSolver.cs)、[Services/MathText.cs](../Services/MathText.cs)、[Services/MathTypesetter.cs](../Services/MathTypesetter.cs)、[Services/Rational.cs](../Services/Rational.cs)

引用本组的模块　[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M09 抽号与名单](#m09)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M35 系统功能与优化](#m35)

本组引用的模块　[M02 日志与崩溃](#m02)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M38 主题与窗口](#m38)

## M14

**化学配平**　核对系数、非法元素提示和收藏重载

入口与实现

[Pages/Tools/ChemistryPage.xaml](../Pages/Tools/ChemistryPage.xaml)、[Pages/Tools/ChemistryPage.xaml.cs](../Pages/Tools/ChemistryPage.xaml.cs)、[Pages/Tools/FormulaEditor.cs](../Pages/Tools/FormulaEditor.cs)、[Services/ChemicalFavorites.cs](../Services/ChemicalFavorites.cs)、[Services/ChemicalNotation.cs](../Services/ChemicalNotation.cs)、[Services/ChemistryBalancer.cs](../Services/ChemistryBalancer.cs)、[Services/PeriodicTable.cs](../Services/PeriodicTable.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M32 声音与亮度](#m32)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M13 方程与数学](#m13)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M38 主题与窗口](#m38)

## M15

**哈希校验**　同文件从右键和工具页进入，摘要一致，取消后可重选

入口与实现

[Core/FileHash.cs](../Core/FileHash.cs)、[Pages/Tools/EncodingToolPage.xaml](../Pages/Tools/EncodingToolPage.xaml)、[Pages/Tools/EncodingToolPage.xaml.cs](../Pages/Tools/EncodingToolPage.xaml.cs)、[Views/HashCheckWindow.xaml](../Views/HashCheckWindow.xaml)、[Views/HashCheckWindow.xaml.cs](../Views/HashCheckWindow.xaml.cs)

引用本组的模块　[M04 软件与下载](#m04)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M18 查找与磁盘](#m18)、[M25 启动与托盘](#m25)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)

## M16

**取色与图标**　两个入口取同一图片，核对复制、透明像素和缓存刷新

入口与实现

[Core/IconGlyph.cs](../Core/IconGlyph.cs)、[Pages/Tools/ImageColorToolPage.xaml](../Pages/Tools/ImageColorToolPage.xaml)、[Pages/Tools/ImageColorToolPage.xaml.cs](../Pages/Tools/ImageColorToolPage.xaml.cs)、[Services/AppIconCache.cs](../Services/AppIconCache.cs)、[Services/AppIconService.cs](../Services/AppIconService.cs)、[Services/IconPalette.cs](../Services/IconPalette.cs)、[Services/IconResize.cs](../Services/IconResize.cs)、[Views/CursorGrid.cs](../Views/CursorGrid.cs)、[Views/ImageColorWindow.xaml](../Views/ImageColorWindow.xaml)、[Views/ImageColorWindow.xaml.cs](../Views/ImageColorWindow.xaml.cs)

引用本组的模块　[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M17 二维码与文件分享](#m17)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M32 声音与亮度](#m32)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M17

**二维码与文件分享**　测试网传输后关窗，确认链接失效与资源释放

入口与实现

[Core/FirewallRule.cs](../Core/FirewallRule.cs)、[Pages/Tools/QrCodeToolPage.xaml](../Pages/Tools/QrCodeToolPage.xaml)、[Pages/Tools/QrCodeToolPage.xaml.cs](../Pages/Tools/QrCodeToolPage.xaml.cs)、[Services/FirewallGateway.cs](../Services/FirewallGateway.cs)、[Services/QrCodeImage.cs](../Services/QrCodeImage.cs)、[Services/QrFileShareServer.cs](../Services/QrFileShareServer.cs)、[Views/Share/QrShareWindow.xaml](../Views/Share/QrShareWindow.xaml)、[Views/Share/QrShareWindow.xaml.cs](../Views/Share/QrShareWindow.xaml.cs)

引用本组的模块　[M04 软件与下载](#m04)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M11 课堂喊话](#m11)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M25 启动与托盘](#m25)、[M38 主题与窗口](#m38)

## M18

**查找与磁盘**　无权限目录可跳过，取消扫描后重开，核对容量单位

入口与实现

[Core/ByteDisplay.cs](../Core/ByteDisplay.cs)、[Pages/Tools/DiskMapPage.xaml](../Pages/Tools/DiskMapPage.xaml)、[Pages/Tools/DiskMapPage.xaml.cs](../Pages/Tools/DiskMapPage.xaml.cs)、[Services/DiskUsage.cs](../Services/DiskUsage.cs)、[Services/FileSearchService.cs](../Services/FileSearchService.cs)、[Services/TreemapLayout.cs](../Services/TreemapLayout.cs)、[Views/FileSearchWindow.xaml](../Views/FileSearchWindow.xaml)、[Views/FileSearchWindow.xaml.cs](../Views/FileSearchWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M15 哈希校验](#m15)、[M21 AI顾问](#m21)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M31 截图与贴图](#m31)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M19

**文档库**　打开本地样例，跟随链接再返回，重启检查阅读位置

入口与实现

[Controls/DocView.cs](../Controls/DocView.cs)、[Core/PageContextDoc.cs](../Core/PageContextDoc.cs)、[Pages/DocArticlePage.xaml](../Pages/DocArticlePage.xaml)、[Pages/DocArticlePage.xaml.cs](../Pages/DocArticlePage.xaml.cs)、[Pages/DocLibraryPage.xaml](../Pages/DocLibraryPage.xaml)、[Pages/DocLibraryPage.xaml.cs](../Pages/DocLibraryPage.xaml.cs)、[Services/Docs/CnelDocs.cs](../Services/Docs/CnelDocs.cs)、[Services/Docs/DocArticle.cs](../Services/Docs/DocArticle.cs)、[Services/Docs/DocBlock.cs](../Services/Docs/DocBlock.cs)、[Services/Docs/DocInline.cs](../Services/Docs/DocInline.cs)、[Services/Docs/DocLibrary.cs](../Services/Docs/DocLibrary.cs)、[Services/Docs/DocLinks.cs](../Services/Docs/DocLinks.cs)、[Services/Docs/DocReading.cs](../Services/Docs/DocReading.cs)、[Services/Docs/DocxDocParser.cs](../Services/Docs/DocxDocParser.cs)、[Services/Docs/HtmlMarkdown.cs](../Services/Docs/HtmlMarkdown.cs)、[Services/Docs/MarkdownDocParser.cs](../Services/Docs/MarkdownDocParser.cs)、[Services/Docs/PlainTextDocParser.cs](../Services/Docs/PlainTextDocParser.cs)

引用本组的模块　[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M21 AI顾问](#m21)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M14 化学配平](#m14)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M32 声音与亮度](#m32)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)

## M20

**Markdown与演示**　从托盘与文件关联打开同一文档，验证保存、导出、演示、代码块、外链和相对图片

入口与实现

[Core/MarkdownExport.cs](../Core/MarkdownExport.cs)、[Core/MarkdownSyntax.cs](../Core/MarkdownSyntax.cs)、[Core/MarkdownText.cs](../Core/MarkdownText.cs)、[Core/MarkdownView.cs](../Core/MarkdownView.cs)、[Views/Markdown/MicaEditorWindow.xaml](../Views/Markdown/MicaEditorWindow.xaml)、[Views/Markdown/MicaEditorWindow.xaml.cs](../Views/Markdown/MicaEditorWindow.xaml.cs)、[Views/Markdown/MicaPresentationWindow.xaml](../Views/Markdown/MicaPresentationWindow.xaml)、[Views/Markdown/MicaPresentationWindow.xaml.cs](../Views/Markdown/MicaPresentationWindow.xaml.cs)

引用本组的模块　[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M21 AI顾问](#m21)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)

## M21

**AI顾问**　取消后立即重发，切页核对消息顺序，拒绝未授权工具

入口与实现

[Controls/AiActionBar.cs](../Controls/AiActionBar.cs)、[Controls/HubAiFlyout.xaml](../Controls/HubAiFlyout.xaml)、[Controls/HubAiFlyout.xaml.cs](../Controls/HubAiFlyout.xaml.cs)、[Core/AiTimeBudget.cs](../Core/AiTimeBudget.cs)、[Pages/HubAiPage.Messages.cs](../Pages/HubAiPage.Messages.cs)、[Pages/HubAiPage.Request.cs](../Pages/HubAiPage.Request.cs)、[Pages/HubAiPage.Snapshot.cs](../Pages/HubAiPage.Snapshot.cs)、[Pages/HubAiPage.xaml](../Pages/HubAiPage.xaml)、[Pages/HubAiPage.xaml.cs](../Pages/HubAiPage.xaml.cs)、[Pages/HubAiSettingsPage.xaml](../Pages/HubAiSettingsPage.xaml)、[Pages/HubAiSettingsPage.xaml.cs](../Pages/HubAiSettingsPage.xaml.cs)、[Services/HubAi/ActiveTools.cs](../Services/HubAi/ActiveTools.cs)、[Services/HubAi/AiActions.cs](../Services/HubAi/AiActions.cs)、[Services/HubAi/AiChatService.cs](../Services/HubAi/AiChatService.cs)、[Services/HubAi/AiClient.cs](../Services/HubAi/AiClient.cs)、[Services/HubAi/AiModel.cs](../Services/HubAi/AiModel.cs)、[Services/HubAi/AiProvider.cs](../Services/HubAi/AiProvider.cs)、[Services/HubAi/BuiltinTools.cs](../Services/HubAi/BuiltinTools.cs)、[Services/HubAi/ChatSession.cs](../Services/HubAi/ChatSession.cs)、[Services/HubAi/HistoryRepair.cs](../Services/HubAi/HistoryRepair.cs)、[Services/HubAi/HubAiRuntime.cs](../Services/HubAi/HubAiRuntime.cs)、[Services/HubAi/PublicPages.cs](../Services/HubAi/PublicPages.cs)、[Services/HubAi/SecretStore.cs](../Services/HubAi/SecretStore.cs)、[Services/HubAi/ToolPack.cs](../Services/HubAi/ToolPack.cs)、[Services/HubAi/ToolPackInstaller.cs](../Services/HubAi/ToolPackInstaller.cs)、[Services/HubAi/ToolRunner.cs](../Services/HubAi/ToolRunner.cs)、[Services/HubAi/WebTools.cs](../Services/HubAi/WebTools.cs)

引用本组的模块　[M06 导航与搜索](#m06)、[M23 设置与迁移](#m23)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)

## M22

**反馈**　两页选择附件后取消，测试端失败不丢输入

入口与实现

[Data/Feedback.cs](../Data/Feedback.cs)、[Pages/FeedbackFormPage.xaml](../Pages/FeedbackFormPage.xaml)、[Pages/FeedbackFormPage.xaml.cs](../Pages/FeedbackFormPage.xaml.cs)、[Pages/FeedbackPage.xaml](../Pages/FeedbackPage.xaml)、[Pages/FeedbackPage.xaml.cs](../Pages/FeedbackPage.xaml.cs)、[Services/FeedbackSubmit.cs](../Services/FeedbackSubmit.cs)、[Views/QqFeedback.cs](../Views/QqFeedback.cs)、[Views/QqFeedbackFlyoutWindow.xaml](../Views/QqFeedbackFlyoutWindow.xaml)、[Views/QqFeedbackFlyoutWindow.xaml.cs](../Views/QqFeedbackFlyoutWindow.xaml.cs)、[Views/QqFeedbackGuideWindow.xaml](../Views/QqFeedbackGuideWindow.xaml)、[Views/QqFeedbackGuideWindow.xaml.cs](../Views/QqFeedbackGuideWindow.xaml.cs)

引用本组的模块　[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)

本组引用的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M23

**设置与迁移**　老配置缺字段、主文件缺失/损坏、备份占用分别加载，首次恢复保存保护备份，保存两次其他偏好不变

入口与实现

[Controls/ExperimentalBadge.xaml](../Controls/ExperimentalBadge.xaml)、[Controls/ExperimentalBadge.xaml.cs](../Controls/ExperimentalBadge.xaml.cs)、[Core/SettingsMerge.cs](../Core/SettingsMerge.cs)、[Data/ExperimentalFeature.cs](../Data/ExperimentalFeature.cs)、[Data/ExperimentalFeatureCatalog.cs](../Data/ExperimentalFeatureCatalog.cs)、[Pages/ExperimentalPage.xaml](../Pages/ExperimentalPage.xaml)、[Pages/ExperimentalPage.xaml.cs](../Pages/ExperimentalPage.xaml.cs)、[Pages/SettingsPage.xaml](../Pages/SettingsPage.xaml)、[Pages/SettingsPage.xaml.cs](../Pages/SettingsPage.xaml.cs)、[Services/ConfigMigration.cs](../Services/ConfigMigration.cs)、[Services/FeatureGate.cs](../Services/FeatureGate.cs)、[Services/SettingsFile.cs](../Services/SettingsFile.cs)、[Services/SettingsStore.cs](../Services/SettingsStore.cs)、[Views/FeatureGateDialog.xaml](../Views/FeatureGateDialog.xaml)、[Views/FeatureGateDialog.xaml.cs](../Views/FeatureGateDialog.xaml.cs)、[Views/Migration/MigrationWindow.xaml](../Views/Migration/MigrationWindow.xaml)、[Views/Migration/MigrationWindow.xaml.cs](../Views/Migration/MigrationWindow.xaml.cs)、[Views/SettingsInfoDialog.xaml](../Views/SettingsInfoDialog.xaml)、[Views/SettingsInfoDialog.xaml.cs](../Views/SettingsInfoDialog.xaml.cs)

引用本组的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M18 查找与磁盘](#m18)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)

本组引用的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M21 AI顾问](#m21)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

## M24

**首次引导**　新用户离线再联网，返回上一步不丢选择，完成后重开不重复

入口与实现

[Controls/OobeWelcomeIntro.xaml](../Controls/OobeWelcomeIntro.xaml)、[Controls/OobeWelcomeIntro.xaml.cs](../Controls/OobeWelcomeIntro.xaml.cs)、[Views/Oobe/OobeAgreementPage.xaml](../Views/Oobe/OobeAgreementPage.xaml)、[Views/Oobe/OobeAgreementPage.xaml.cs](../Views/Oobe/OobeAgreementPage.xaml.cs)、[Views/Oobe/OobeAiPage.xaml](../Views/Oobe/OobeAiPage.xaml)、[Views/Oobe/OobeAiPage.xaml.cs](../Views/Oobe/OobeAiPage.xaml.cs)、[Views/Oobe/OobeAppearancePage.xaml](../Views/Oobe/OobeAppearancePage.xaml)、[Views/Oobe/OobeAppearancePage.xaml.cs](../Views/Oobe/OobeAppearancePage.xaml.cs)、[Views/Oobe/OobeDownloadsPage.xaml](../Views/Oobe/OobeDownloadsPage.xaml)、[Views/Oobe/OobeDownloadsPage.xaml.cs](../Views/Oobe/OobeDownloadsPage.xaml.cs)、[Views/Oobe/OobeDraft.cs](../Views/Oobe/OobeDraft.cs)、[Views/Oobe/OobeFinishPage.xaml](../Views/Oobe/OobeFinishPage.xaml)、[Views/Oobe/OobeFinishPage.xaml.cs](../Views/Oobe/OobeFinishPage.xaml.cs)、[Views/Oobe/OobeMotion.cs](../Views/Oobe/OobeMotion.cs)、[Views/Oobe/OobeScreenshotPage.xaml](../Views/Oobe/OobeScreenshotPage.xaml)、[Views/Oobe/OobeScreenshotPage.xaml.cs](../Views/Oobe/OobeScreenshotPage.xaml.cs)、[Views/Oobe/OobeSession.cs](../Views/Oobe/OobeSession.cs)、[Views/Oobe/OobeSidebarModulesPage.xaml](../Views/Oobe/OobeSidebarModulesPage.xaml)、[Views/Oobe/OobeSidebarModulesPage.xaml.cs](../Views/Oobe/OobeSidebarModulesPage.xaml.cs)、[Views/Oobe/OobeSidebarPage.xaml](../Views/Oobe/OobeSidebarPage.xaml)、[Views/Oobe/OobeSidebarPage.xaml.cs](../Views/Oobe/OobeSidebarPage.xaml.cs)、[Views/Oobe/OobeStartupPage.xaml](../Views/Oobe/OobeStartupPage.xaml)、[Views/Oobe/OobeStartupPage.xaml.cs](../Views/Oobe/OobeStartupPage.xaml.cs)、[Views/Oobe/OobeUpdatePage.xaml](../Views/Oobe/OobeUpdatePage.xaml)、[Views/Oobe/OobeUpdatePage.xaml.cs](../Views/Oobe/OobeUpdatePage.xaml.cs)、[Views/Oobe/OobeUsbPage.xaml](../Views/Oobe/OobeUsbPage.xaml)、[Views/Oobe/OobeUsbPage.xaml.cs](../Views/Oobe/OobeUsbPage.xaml.cs)、[Views/Oobe/OobeWelcomePage.xaml](../Views/Oobe/OobeWelcomePage.xaml)、[Views/Oobe/OobeWelcomePage.xaml.cs](../Views/Oobe/OobeWelcomePage.xaml.cs)、[Views/WelcomeWindow.xaml](../Views/WelcomeWindow.xaml)、[Views/WelcomeWindow.xaml.cs](../Views/WelcomeWindow.xaml.cs)

引用本组的模块　[M08 侧栏与固定项](#m08)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M32 声音与亮度](#m32)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

## M25

**启动与托盘**　最小化启动再二次唤醒，关窗入托盘，右键带文件只打开一次

入口与实现

[App.xaml](../App.xaml)、[App.xaml.cs](../App.xaml.cs)、[Core/ShellNotify.cs](../Core/ShellNotify.cs)、[Core/StartupRules.cs](../Core/StartupRules.cs)、[MainWindow.Tray.cs](../MainWindow.Tray.cs)、[MainWindow.Window.cs](../MainWindow.Window.cs)、[MainWindow.xaml](../MainWindow.xaml)、[MainWindow.xaml.cs](../MainWindow.xaml.cs)、[Program.cs](../Program.cs)、[Services/AppLinks.cs](../Services/AppLinks.cs)、[Services/LaunchSplash.cs](../Services/LaunchSplash.cs)、[Services/ShellLauncher.cs](../Services/ShellLauncher.cs)、[Services/ShellMenu.cs](../Services/ShellMenu.cs)、[Services/ShellTargetQueue.cs](../Services/ShellTargetQueue.cs)、[Services/TopmostGuard.cs](../Services/TopmostGuard.cs)、[Services/TrayIcon.cs](../Services/TrayIcon.cs)、[Views/TrayMenuWindow.xaml](../Views/TrayMenuWindow.xaml)、[Views/TrayMenuWindow.xaml.cs](../Views/TrayMenuWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)

本组引用的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M20 Markdown与演示](#m20)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

## M26

**升级与运行库**　按迁移指南验证瘦包优先、历史包与混装保护、失败改用同版完整包、缺包提示、取消、过期标记与回滚重启

入口与实现

[Bootstrapper/Program.cs](../Bootstrapper/Program.cs)、[Core/BuildIdentity.cs](../Core/BuildIdentity.cs)、[MainWindow.Updates.cs](../MainWindow.Updates.cs)、[Pages/ChangelogPage.xaml](../Pages/ChangelogPage.xaml)、[Pages/ChangelogPage.xaml.cs](../Pages/ChangelogPage.xaml.cs)、[Pages/Tools/DotNetPage.xaml](../Pages/Tools/DotNetPage.xaml)、[Pages/Tools/DotNetPage.xaml.cs](../Pages/Tools/DotNetPage.xaml.cs)、[Services/DotNetEnvironment.cs](../Services/DotNetEnvironment.cs)、[Services/Updating/UpdateFlow.cs](../Services/Updating/UpdateFlow.cs)、[Services/Updating/UpdateInstallModes.cs](../Services/Updating/UpdateInstallModes.cs)、[Services/Updating/UpdateResume.cs](../Services/Updating/UpdateResume.cs)、[Services/VersionHistory.cs](../Services/VersionHistory.cs)、[Shared/Updating/GitHubReleaseSource.cs](../Shared/Updating/GitHubReleaseSource.cs)、[Shared/Updating/IUpdateSource.cs](../Shared/Updating/IUpdateSource.cs)、[Shared/Updating/InstallLayout.cs](../Shared/Updating/InstallLayout.cs)、[Shared/Updating/InstallerCleanup.cs](../Shared/Updating/InstallerCleanup.cs)、[Shared/Updating/ReleaseTagRules.cs](../Shared/Updating/ReleaseTagRules.cs)、[Shared/Updating/RollbackCache.cs](../Shared/Updating/RollbackCache.cs)、[Shared/Updating/RuntimeProbe.cs](../Shared/Updating/RuntimeProbe.cs)、[Shared/Updating/SlimPackageGate.cs](../Shared/Updating/SlimPackageGate.cs)、[Shared/Updating/UpdateCandidatePicker.cs](../Shared/Updating/UpdateCandidatePicker.cs)、[Shared/Updating/UpdateModels.cs](../Shared/Updating/UpdateModels.cs)、[Shared/Updating/UpdateNotice.cs](../Shared/Updating/UpdateNotice.cs)、[Shared/Updating/UpdateSelection.cs](../Shared/Updating/UpdateSelection.cs)、[Shared/Updating/UpdateService.cs](../Shared/Updating/UpdateService.cs)、[Views/ChangelogWindow.xaml](../Views/ChangelogWindow.xaml)、[Views/ChangelogWindow.xaml.cs](../Views/ChangelogWindow.xaml.cs)、[Views/RollbackDialog.xaml](../Views/RollbackDialog.xaml)、[Views/RollbackDialog.xaml.cs](../Views/RollbackDialog.xaml.cs)、[Views/VersionHistoryDialog.xaml](../Views/VersionHistoryDialog.xaml)、[Views/VersionHistoryDialog.xaml.cs](../Views/VersionHistoryDialog.xaml.cs)、[Views/VersionSettingsWindow.xaml](../Views/VersionSettingsWindow.xaml)、[Views/VersionSettingsWindow.xaml.cs](../Views/VersionSettingsWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M33 自动关机](#m33)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M14 化学配平](#m14)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M34 进程与白板守护](#m34)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M27

**代理与恢复**　隔离机修改外部代理后恢复，保留第三方配置，验证证书清理重试

入口与实现

[Pages/LocalProxyPage.xaml](../Pages/LocalProxyPage.xaml)、[Pages/LocalProxyPage.xaml.cs](../Pages/LocalProxyPage.xaml.cs)、[Services/LocalProxy/AcceleratorAuth.cs](../Services/LocalProxy/AcceleratorAuth.cs)、[Services/LocalProxy/LocalProxyBreaker.cs](../Services/LocalProxy/LocalProxyBreaker.cs)、[Services/LocalProxy/LocalProxyCertificateAuthority.cs](../Services/LocalProxy/LocalProxyCertificateAuthority.cs)、[Services/LocalProxy/LocalProxyLog.cs](../Services/LocalProxy/LocalProxyLog.cs)、[Services/LocalProxy/LocalProxyMetrics.cs](../Services/LocalProxy/LocalProxyMetrics.cs)、[Services/LocalProxy/LocalProxyPolicy.cs](../Services/LocalProxy/LocalProxyPolicy.cs)、[Services/LocalProxy/LocalProxyServer.cs](../Services/LocalProxy/LocalProxyServer.cs)、[Services/LocalProxy/LocalProxyService.cs](../Services/LocalProxy/LocalProxyService.cs)、[Services/LocalProxy/LocalProxySystemProxy.cs](../Services/LocalProxy/LocalProxySystemProxy.cs)、[Services/LocalProxy/NetworkRecovery.cs](../Services/LocalProxy/NetworkRecovery.cs)、[Services/LocalProxy/ProxyHelper/ProxyAccelerationService.cs](../Services/LocalProxy/ProxyHelper/ProxyAccelerationService.cs)、[Services/LocalProxy/ProxyHelper/ProxyCertificateStore.cs](../Services/LocalProxy/ProxyHelper/ProxyCertificateStore.cs)、[Services/LocalProxy/ProxyHelper/ProxyHelperClient.cs](../Services/LocalProxy/ProxyHelper/ProxyHelperClient.cs)、[Services/LocalProxy/ProxyHelper/ProxyHelperHost.cs](../Services/LocalProxy/ProxyHelper/ProxyHelperHost.cs)、[Services/LocalProxy/ProxyHelper/ProxyHosts.cs](../Services/LocalProxy/ProxyHelper/ProxyHosts.cs)、[Services/LocalProxy/ProxyHelper/ProxyRule.cs](../Services/LocalProxy/ProxyHelper/ProxyRule.cs)、[Services/NetDiagnostics.cs](../Services/NetDiagnostics.cs)、[Shared/Net/LocalProxyRoute.cs](../Shared/Net/LocalProxyRoute.cs)、[Views/LocalProxyGlobalDialog.xaml](../Views/LocalProxyGlobalDialog.xaml)、[Views/LocalProxyGlobalDialog.xaml.cs](../Views/LocalProxyGlobalDialog.xaml.cs)、[Views/LocalProxyInfoDialog.xaml](../Views/LocalProxyInfoDialog.xaml)、[Views/LocalProxyInfoDialog.xaml.cs](../Views/LocalProxyInfoDialog.xaml.cs)、[Views/NetTestDialog.xaml](../Views/NetTestDialog.xaml)、[Views/NetTestDialog.xaml.cs](../Views/NetTestDialog.xaml.cs)

引用本组的模块　[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M31 截图与贴图](#m31)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M06 导航与搜索](#m06)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)

## M28

**设备身份与协议**　使用模拟端测试超时、身份失效、非法链接与脱敏日志

入口与实现

[Core/GithubMirror.cs](../Core/GithubMirror.cs)、[Core/HttpHeadReader.cs](../Core/HttpHeadReader.cs)、[Core/NetAudit.cs](../Core/NetAudit.cs)、[Core/UrlGuard.cs](../Core/UrlGuard.cs)、[Services/AgeEncryption.cs](../Services/AgeEncryption.cs)、[Services/ChaCha20Poly1305Managed.cs](../Services/ChaCha20Poly1305Managed.cs)、[Services/GithubImport.cs](../Services/GithubImport.cs)、[Services/License/AuthHandler.cs](../Services/License/AuthHandler.cs)、[Services/License/ClientAuth.cs](../Services/License/ClientAuth.cs)、[Services/License/LicenseStore.cs](../Services/License/LicenseStore.cs)、[Services/Telemetry.cs](../Services/Telemetry.cs)、[Shared/Backend/DeviceFingerprint.cs](../Shared/Backend/DeviceFingerprint.cs)、[Shared/Backend/DeviceIdentity.cs](../Shared/Backend/DeviceIdentity.cs)、[Shared/Backend/PresenceHeartbeat.cs](../Shared/Backend/PresenceHeartbeat.cs)、[Shared/Core/ServiceEndpoints.cs](../Shared/Core/ServiceEndpoints.cs)、[Shared/Net/GithubContentSync.cs](../Shared/Net/GithubContentSync.cs)、[Shared/Net/GithubRoute.cs](../Shared/Net/GithubRoute.cs)、[Shared/Net/MirrorSign.cs](../Shared/Net/MirrorSign.cs)、[Shared/Platform/HttpTls.cs](../Shared/Platform/HttpTls.cs)、[Shared/Platform/OsInfo.cs](../Shared/Platform/OsInfo.cs)、[Shared/SharedHost.cs](../Shared/SharedHost.cs)、[Views/LicenseDialog.cs](../Views/LicenseDialog.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M11 课堂喊话](#m11)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M32 声音与亮度](#m32)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M10 时钟与计时](#m10)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M34 进程与白板守护](#m34)、[M36 诊断与修复](#m36)、[M40 资源与内存](#m40)

## M29

**U盘与弹窗**　插拔测试盘、占用退出、多屏切换及跨卷最近文件排序，确认监视器与动画释放

入口与实现

[Pages/UsbToolPage.xaml](../Pages/UsbToolPage.xaml)、[Pages/UsbToolPage.xaml.cs](../Pages/UsbToolPage.xaml.cs)、[Services/Usb/UsbDeviceService.cs](../Services/Usb/UsbDeviceService.cs)、[Services/Usb/UsbInsertWatcher.cs](../Services/Usb/UsbInsertWatcher.cs)、[Services/Usb/UsbModels.cs](../Services/Usb/UsbModels.cs)、[Services/Usb/UsbNative.cs](../Services/Usb/UsbNative.cs)、[Services/Usb/UsbOccupancy.cs](../Services/Usb/UsbOccupancy.cs)、[Services/Usb/UsbPortPosition.cs](../Services/Usb/UsbPortPosition.cs)、[Services/Usb/UsbRecentFiles.cs](../Services/Usb/UsbRecentFiles.cs)、[Services/Usb/UsbRecentMonitor.cs](../Services/Usb/UsbRecentMonitor.cs)、[Views/UsbArrivalFlyoutWindow.Animation.cs](../Views/UsbArrivalFlyoutWindow.Animation.cs)、[Views/UsbArrivalFlyoutWindow.Dock.cs](../Views/UsbArrivalFlyoutWindow.Dock.cs)、[Views/UsbArrivalFlyoutWindow.Interaction.cs](../Views/UsbArrivalFlyoutWindow.Interaction.cs)、[Views/UsbArrivalFlyoutWindow.Shape.cs](../Views/UsbArrivalFlyoutWindow.Shape.cs)、[Views/UsbArrivalFlyoutWindow.xaml](../Views/UsbArrivalFlyoutWindow.xaml)、[Views/UsbArrivalFlyoutWindow.xaml.cs](../Views/UsbArrivalFlyoutWindow.xaml.cs)、[Views/UsbPortGlowOverlay.cs](../Views/UsbPortGlowOverlay.cs)、[Views/UsbPortReminder.cs](../Views/UsbPortReminder.cs)、[Views/UsbPortWarningWindow.xaml](../Views/UsbPortWarningWindow.xaml)、[Views/UsbPortWarningWindow.xaml.cs](../Views/UsbPortWarningWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M18 查找与磁盘](#m18)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M37 卸载与清理](#m37)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M18 查找与磁盘](#m18)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M30

**PPT触控**　放映切页再退出，核对触控菜单、指针和键盘状态恢复

入口与实现

[Pages/PptTouchPage.xaml](../Pages/PptTouchPage.xaml)、[Pages/PptTouchPage.xaml.cs](../Pages/PptTouchPage.xaml.cs)、[Services/PptMenu.cs](../Services/PptMenu.cs)、[Services/PptPointerState.cs](../Services/PptPointerState.cs)、[Services/PptTouch.cs](../Services/PptTouch.cs)、[Services/PptTouchSwitch.cs](../Services/PptTouchSwitch.cs)、[Services/TeachingActions.cs](../Services/TeachingActions.cs)、[Services/VirtualKeyboardRetire.cs](../Services/VirtualKeyboardRetire.cs)、[Views/PptMenuWindow.xaml](../Views/PptMenuWindow.xaml)、[Views/PptMenuWindow.xaml.cs](../Views/PptMenuWindow.xaml.cs)

引用本组的模块　[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M29 U盘与弹窗](#m29)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M29 U盘与弹窗](#m29)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M33 自动关机](#m33)、[M34 进程与白板守护](#m34)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)

## M31

**截图与贴图**　双屏不同缩放下框选，取消再截图，核对贴图坐标和保存路径

入口与实现

[Services/OcrService.cs](../Services/OcrService.cs)、[Services/ScreenCapture.cs](../Services/ScreenCapture.cs)、[Services/ScrollCapture.cs](../Services/ScrollCapture.cs)、[Services/ShotSaver.cs](../Services/ShotSaver.cs)、[Views/FreeViewWindow.xaml](../Views/FreeViewWindow.xaml)、[Views/FreeViewWindow.xaml.cs](../Views/FreeViewWindow.xaml.cs)、[Views/ScrollCaptureBar.xaml](../Views/ScrollCaptureBar.xaml)、[Views/ScrollCaptureBar.xaml.cs](../Views/ScrollCaptureBar.xaml.cs)、[Views/SnipEditorWindow.xaml](../Views/SnipEditorWindow.xaml)、[Views/SnipEditorWindow.xaml.cs](../Views/SnipEditorWindow.xaml.cs)、[Views/SnipOverlayWindow.xaml](../Views/SnipOverlayWindow.xaml)、[Views/SnipOverlayWindow.xaml.cs](../Views/SnipOverlayWindow.xaml.cs)、[Views/StickerWindow.xaml](../Views/StickerWindow.xaml)、[Views/StickerWindow.xaml.cs](../Views/StickerWindow.xaml.cs)

引用本组的模块　[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M18 查找与磁盘](#m18)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M32 声音与亮度](#m32)、[M35 系统功能与优化](#m35)、[M38 主题与窗口](#m38)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M32 声音与亮度](#m32)、[M38 主题与窗口](#m38)

## M32

**声音与亮度**　更换默认音频设备与显示器，核对混音、静音和亮度同步

入口与实现

[Services/Audio/AudioInterop.cs](../Services/Audio/AudioInterop.cs)、[Services/Audio/AudioService.cs](../Services/Audio/AudioService.cs)、[Services/BrightnessService.cs](../Services/BrightnessService.cs)、[Services/DisplayCapabilities.cs](../Services/DisplayCapabilities.cs)、[Views/VolumeFlyoutGroup.cs](../Views/VolumeFlyoutGroup.cs)、[Views/VolumeMixerWindow.xaml](../Views/VolumeMixerWindow.xaml)、[Views/VolumeMixerWindow.xaml.cs](../Views/VolumeMixerWindow.xaml.cs)、[Views/VolumeWindow.xaml](../Views/VolumeWindow.xaml)、[Views/VolumeWindow.xaml.cs](../Views/VolumeWindow.xaml.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M08 侧栏与固定项](#m08)、[M19 文档库](#m19)、[M21 AI顾问](#m21)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)

本组引用的模块　[M02 日志与崩溃](#m02)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M25 启动与托盘](#m25)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M38 主题与窗口](#m38)

## M33

**自动关机**　测试副本设定未来时刻并取消，重开后无残留计划

入口与实现

[Data/AutoShutdown.cs](../Data/AutoShutdown.cs)、[Pages/AutoShutdownPage.xaml](../Pages/AutoShutdownPage.xaml)、[Pages/AutoShutdownPage.xaml.cs](../Pages/AutoShutdownPage.xaml.cs)

引用本组的模块　[M07 工具宿主](#m07)、[M25 启动与托盘](#m25)、[M30 PPT触控](#m30)

本组引用的模块　[M02 日志与崩溃](#m02)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)

## M34

**进程与白板守护**　隔离测试进程验证启停和例外，退出后不再监听

入口与实现

[Data/EasiNoteGuard.cs](../Data/EasiNoteGuard.cs)、[Data/ProcessGuard.cs](../Data/ProcessGuard.cs)、[Pages/EasiNoteGuardPage.xaml](../Pages/EasiNoteGuardPage.xaml)、[Pages/EasiNoteGuardPage.xaml.cs](../Pages/EasiNoteGuardPage.xaml.cs)、[Pages/ProcessGuardPage.xaml](../Pages/ProcessGuardPage.xaml)、[Pages/ProcessGuardPage.xaml.cs](../Pages/ProcessGuardPage.xaml.cs)

引用本组的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M12 函数图像](#m12)、[M15 哈希校验](#m15)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M30 PPT触控](#m30)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M25 启动与托盘](#m25)、[M36 诊断与修复](#m36)

## M35

**系统功能与优化**　快照机检查拒绝提权、写后重读、还原和重启提示

入口与实现

[Core/ElevationGuard.cs](../Core/ElevationGuard.cs)、[Core/SysFeatures/PageFileRules.cs](../Core/SysFeatures/PageFileRules.cs)、[Core/SysFeatures/SysFeatureDef.cs](../Core/SysFeatures/SysFeatureDef.cs)、[Core/SysFeatures/SysFeatureRules.cs](../Core/SysFeatures/SysFeatureRules.cs)、[Core/Tweaks/TweakDef.cs](../Core/Tweaks/TweakDef.cs)、[Core/Tweaks/TweakRules.cs](../Core/Tweaks/TweakRules.cs)、[Data/SysFeatures/SystemFeatureCatalog.cs](../Data/SysFeatures/SystemFeatureCatalog.cs)、[Data/Tweaks/TweakCatalog.cs](../Data/Tweaks/TweakCatalog.cs)、[Pages/PageFilePage.xaml](../Pages/PageFilePage.xaml)、[Pages/PageFilePage.xaml.cs](../Pages/PageFilePage.xaml.cs)、[Pages/SystemFeaturesPage.xaml](../Pages/SystemFeaturesPage.xaml)、[Pages/SystemFeaturesPage.xaml.cs](../Pages/SystemFeaturesPage.xaml.cs)、[Pages/SystemTweaksPage.xaml](../Pages/SystemTweaksPage.xaml)、[Pages/SystemTweaksPage.xaml.cs](../Pages/SystemTweaksPage.xaml.cs)、[Services/PageFileService.cs](../Services/PageFileService.cs)、[Services/SystemFeatures.cs](../Services/SystemFeatures.cs)、[Services/TweakStore.cs](../Services/TweakStore.cs)

引用本组的模块　[M07 工具宿主](#m07)、[M25 启动与托盘](#m25)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M10 时钟与计时](#m10)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M19 文档库](#m19)、[M25 启动与托盘](#m25)、[M31 截图与贴图](#m31)、[M36 诊断与修复](#m36)、[M38 主题与窗口](#m38)

## M36

**诊断与修复**　只读扫描后取消，隔离机复查修复与启动项原值恢复

入口与实现

[Core/SystemInfo.cs](../Core/SystemInfo.cs)、[Pages/MachineCheckPage.xaml](../Pages/MachineCheckPage.xaml)、[Pages/MachineCheckPage.xaml.cs](../Pages/MachineCheckPage.xaml.cs)、[Pages/StartupPage.xaml](../Pages/StartupPage.xaml)、[Pages/StartupPage.xaml.cs](../Pages/StartupPage.xaml.cs)、[Pages/SystemRepairPage.xaml](../Pages/SystemRepairPage.xaml)、[Pages/SystemRepairPage.xaml.cs](../Pages/SystemRepairPage.xaml.cs)、[Services/Diagnostics/MachineDiagnosis.cs](../Services/Diagnostics/MachineDiagnosis.cs)、[Services/Diagnostics/MachineDigest.cs](../Services/Diagnostics/MachineDigest.cs)、[Services/Diagnostics/MachineProbe.cs](../Services/Diagnostics/MachineProbe.cs)、[Services/Diagnostics/MachineSnapshot.cs](../Services/Diagnostics/MachineSnapshot.cs)、[Services/MachineCheck.cs](../Services/MachineCheck.cs)、[Services/StartupItems.cs](../Services/StartupItems.cs)、[Services/StoreRepair.cs](../Services/StoreRepair.cs)、[Services/SystemRepair.cs](../Services/SystemRepair.cs)

引用本组的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M37 卸载与清理](#m37)、[M38 主题与窗口](#m38)

## M37

**卸载与清理**　测试样本预览、隔离与恢复，确认非目标目录不受影响

入口与实现

[Controls/AppDataLook.cs](../Controls/AppDataLook.cs)、[Pages/AppDataPage.xaml](../Pages/AppDataPage.xaml)、[Pages/AppDataPage.xaml.cs](../Pages/AppDataPage.xaml.cs)、[Pages/GhostFilePage.xaml](../Pages/GhostFilePage.xaml)、[Pages/GhostFilePage.xaml.cs](../Pages/GhostFilePage.xaml.cs)、[Pages/UninstallPage.xaml](../Pages/UninstallPage.xaml)、[Pages/UninstallPage.xaml.cs](../Pages/UninstallPage.xaml.cs)、[Services/AppDataScan.cs](../Services/AppDataScan.cs)、[Services/AppUninstaller.cs](../Services/AppUninstaller.cs)、[Services/CacheHome.cs](../Services/CacheHome.cs)、[Services/Footprint.cs](../Services/Footprint.cs)、[Services/GhostFile.cs](../Services/GhostFile.cs)、[Services/IndirectString.cs](../Services/IndirectString.cs)、[Services/InstalledAppScanner.cs](../Services/InstalledAppScanner.cs)、[Services/InstalledApps.cs](../Services/InstalledApps.cs)、[Services/LeftoverCleaner.cs](../Services/LeftoverCleaner.cs)、[Services/LeftoverDoctor.cs](../Services/LeftoverDoctor.cs)、[Services/LeftoverResolver.cs](../Services/LeftoverResolver.cs)、[Services/LegacyCleanup.cs](../Services/LegacyCleanup.cs)、[Services/QuarantineStore.cs](../Services/QuarantineStore.cs)

引用本组的模块　[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M16 取色与图标](#m16)、[M21 AI顾问](#m21)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M27 代理与恢复](#m27)、[M30 PPT触控](#m30)、[M36 诊断与修复](#m36)、[M40 资源与内存](#m40)

本组引用的模块　[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M32 声音与亮度](#m32)、[M34 进程与白板守护](#m34)、[M35 系统功能与优化](#m35)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M38

**主题与窗口**　主窗和外窗分别换主题，切换缩放，键盘焦点和滚动正常

入口与实现

[Controls/ChipLook.cs](../Controls/ChipLook.cs)、[Controls/MessageDialogs.cs](../Controls/MessageDialogs.cs)、[Core/Converters.cs](../Core/Converters.cs)、[Core/ImplicitOffsetAnimation.cs](../Core/ImplicitOffsetAnimation.cs)、[Core/ModernWindow.cs](../Core/ModernWindow.cs)、[Core/PressBounce.cs](../Core/PressBounce.cs)、[Core/ResponsiveSplit.cs](../Core/ResponsiveSplit.cs)、[Core/TextFit.cs](../Core/TextFit.cs)、[Core/WheelRelay.cs](../Core/WheelRelay.cs)、[Core/WindowChrome.cs](../Core/WindowChrome.cs)、[Core/WindowHandle.cs](../Core/WindowHandle.cs)、[Services/BackdropHost.cs](../Services/BackdropHost.cs)、[Services/ButtonFeel.cs](../Services/ButtonFeel.cs)、[Services/FrostedGlassBackdrop.cs](../Services/FrostedGlassBackdrop.cs)、[Services/MicaBridge.cs](../Services/MicaBridge.cs)、[Services/MicaImagePipe.cs](../Services/MicaImagePipe.cs)、[Services/ThemeBrush.cs](../Services/ThemeBrush.cs)、[Services/ThemeHost.cs](../Services/ThemeHost.cs)、[Views/FlyoutSlider.cs](../Views/FlyoutSlider.cs)、[Views/Palette/RailNavigationViewStyles.xaml](../Views/Palette/RailNavigationViewStyles.xaml)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M12 函数图像](#m12)、[M13 方程与数学](#m13)、[M14 化学配平](#m14)、[M15 哈希校验](#m15)、[M16 取色与图标](#m16)、[M17 二维码与文件分享](#m17)、[M18 查找与磁盘](#m18)、[M19 文档库](#m19)、[M20 Markdown与演示](#m20)、[M21 AI顾问](#m21)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M29 U盘与弹窗](#m29)、[M30 PPT触控](#m30)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)、[M35 系统功能与优化](#m35)、[M36 诊断与修复](#m36)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M03 投稿与预览](#m03)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M31 截图与贴图](#m31)、[M32 声音与亮度](#m32)

## M39

**关于与法律**　查看许可、赞助和关于页，断网时本地文案可读

入口与实现

[Core/LegalText.cs](../Core/LegalText.cs)、[Pages/AboutPage.xaml](../Pages/AboutPage.xaml)、[Pages/AboutPage.xaml.cs](../Pages/AboutPage.xaml.cs)、[Services/LegalTextSource.cs](../Services/LegalTextSource.cs)、[Views/AboutAmbientWindow.xaml](../Views/AboutAmbientWindow.xaml)、[Views/AboutAmbientWindow.xaml.cs](../Views/AboutAmbientWindow.xaml.cs)、[Views/LegalWindow.xaml](../Views/LegalWindow.xaml)、[Views/LegalWindow.xaml.cs](../Views/LegalWindow.xaml.cs)、[Views/SponsorDialog.xaml](../Views/SponsorDialog.xaml)、[Views/SponsorDialog.xaml.cs](../Views/SponsorDialog.xaml.cs)

引用本组的模块　[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)

本组引用的模块　[M02 日志与崩溃](#m02)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M12 函数图像](#m12)、[M14 化学配平](#m14)、[M23 设置与迁移](#m23)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M27 代理与恢复](#m27)、[M28 设备身份与协议](#m28)、[M38 主题与窗口](#m38)、[M40 资源与内存](#m40)

## M40

**资源与内存**　重开页面并清缓存，复查资源回载和后台内存趋势

入口与实现

[Core/LruCache.cs](../Core/LruCache.cs)、[Data/UiText.cs](../Data/UiText.cs)、[Services/EmbeddedAssets.cs](../Services/EmbeddedAssets.cs)、[Services/MemoryTrimmer.cs](../Services/MemoryTrimmer.cs)

引用本组的模块　[M01 查词与翻译](#m01)、[M02 日志与崩溃](#m02)、[M04 软件与下载](#m04)、[M05 公告与首页](#m05)、[M06 导航与搜索](#m06)、[M07 工具宿主](#m07)、[M08 侧栏与固定项](#m08)、[M09 抽号与名单](#m09)、[M10 时钟与计时](#m10)、[M11 课堂喊话](#m11)、[M16 取色与图标](#m16)、[M18 查找与磁盘](#m18)、[M22 反馈](#m22)、[M23 设置与迁移](#m23)、[M24 首次引导](#m24)、[M25 启动与托盘](#m25)、[M26 升级与运行库](#m26)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M37 卸载与清理](#m37)、[M39 关于与法律](#m39)

本组引用的模块　[M02 日志与崩溃](#m02)、[M06 导航与搜索](#m06)、[M10 时钟与计时](#m10)、[M12 函数图像](#m12)、[M18 查找与磁盘](#m18)、[M28 设备身份与协议](#m28)、[M29 U盘与弹窗](#m29)、[M37 卸载与清理](#m37)
