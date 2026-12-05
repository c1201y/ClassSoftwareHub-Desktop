# Markdown 工作台（2026-12-05 重写）

旧实现的三条病：输入卡顿、插入符闪烁不规律、鼠标光标在 I 形与箭头之间跳。
根因不在某个控件，在「每键全文重做 + 整棵控件树重建 + 往 RichEdit 写格式」这个结构上。
工作台是推翻重写的版本：**纯文本 TextBox 编辑 + Markdig 解析 + WebView2 预览**。

- 入口：Markdown 工具页 → 命令栏右侧「⋯」→「工作台」
- 与 `Views/Markdown/TypedownWindow`（整页网页编辑器）、旧 `MarkdownWindow` 三者并存

## 结构

| 层 | 实现 | 为什么 |
| --- | --- | --- |
| 编辑面 | `TextBox`（多行、`TextWrapping=Wrap`） | 没有字符格式模型 → 没有格式写入、没有插入符重算、没有撤销栈被灌满 |
| 解析 | `Markdig` 1.6.0（`UseAdvancedExtensions`） | 表格 / 任务列表 / 脚注 / 自动链接都由它处理，不再手写行扫描 |
| 预览 | 一个 WebView2，导航一次外壳 HTML，之后只换 `#content` 的 innerHTML | 重新 `NavigateToString` 会白屏闪一下、滚动位置也丢 |
| 外壳 | 原生 TitleBar + CommandBar + 文件对话框 | 应用界面一律原生；只有渲染交给网页 |

代码位置：`Services/MarkdownPreview.cs`（HTML 生成与外壳）、`Views/Markdown/MarkdownStudioWindow.xaml(.cs)`（窗口与文件操作）。

## 视图只有两档（2026-12-05 定）

视图菜单只有「编辑」与「预览」，**没有分栏**。分栏意味着编辑时预览必须跟着重排，
那正是输入延迟与插入符节奏被打断的来源；既然目标是「输入就是输入、预览就是预览」，
就不该保留一个随时在后台重算并排版的模式。

- 默认进编辑视图；预览视图下编辑区 `Collapsed`，编辑视图下预览区 `Collapsed`。
- 编辑视图下**完全不解析、不碰 WebView2**。
- WebView2 延迟到**第一次切到预览**才创建（编辑视图下不白占一百多兆），创建完成的导航回调会再看一次视图状态。

## 三个老问题对应的改法

1. **卡顿**：编辑区不再有控件树；预览只在预览视图下渲染，且 300ms 防抖（旧实现即使在「仅编辑」下也照跑）。
2. **插入符**：完全不写字符格式，caret 由 TextBox 自己管，没有东西去重置它的计时器；每键不再改窗口标题（`UpdateChrome` 加了内容比较）。
3. **鼠标光标**：⛔ 编辑栏**不再使用** `MarkdownEditorPane`（那层派生 Grid 把整栏锁成 I 形，与 TextBox 内部在滚动条 / 边缘处的光标互相争夺，同一位置反复闪）。光标交给 TextBox 自己管；左右留白用 `Padding` 而非 `Margin`（Margin 区域不属于控件，会退回箭头），滚动条常显（`Auto` 时出现 / 消失会重排并让边界移动）。

## 保留的功能

打开 / 保存 / 另存为、加粗 / 斜体 / 代码 / 标题 / 列表 / 引用 / 链接 / 图片 / 表格、
查找与全部替换、字体与字号（记在 `SettingsStore.MarkdownEditorFont*`）、
两档视图（编辑 / 预览）、沉浸模式（仍走 `MarkdownStageWindow` 的原生渲染）、
导出文本 / HTML / PDF、拖放打开、Ctrl+S、关闭前的未保存确认、状态行行列计数。

## 与旧实现的差别

- 编辑区**没有语法着色**。这是换掉 RichEditBox 的代价，也是插入符稳定的前提。
- 预览由 Markdig 生成，旧 `Core/MarkdownView` 只用在同一处：沉浸模式。
- 导出仍走 `Core/MarkdownExport`（A4、白底、可打印），与预览的两套样式互不影响。

## 已知限制

- 预览里相对路径的图片走虚拟主机 `csh.markdown`，映射的是**当前文档所在目录**；未保存的新文档映射到「文档」文件夹。
- 代码块没有 token 级高亮（旧版也没有）；要加就在外壳里引本地的 highlight.js。
- 预告片式的实时滚动同步（编辑区滚到哪、预览跟到哪）没做，旧版也没有。
