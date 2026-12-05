# 新版 Markdown 编辑器（Typedown 前端）

- 建立日期：2026-12-05
- 上游：`byxiaozhi/Typedown`，MIT，Copyright (c) 2022 ZZF；许可原文在 `WebTools/typedown/LICENSE-Typedown.txt`
- 入口：Markdown 工具页 → 命令栏右侧「⋯」→「新版编辑器」。旧写作窗不动

## 为什么只搬前端

Typedown 是完整的 WinUI 3 应用：自带 `Typedown.XamlUI` 库、WebView2 合成控制器（反射取 `_rawNative`、P/Invoke 改 `Chrome_WidgetWin_1`）、80 多种语言资源、图片上传服务。整包装进来等于在应用里再塞一个应用。

所以只取它的编辑器前端（React + 内联的 Muya 内核），套进我们已有的 WebView2 基建（`App.WebRuntime` + 虚拟主机映射），外壳、命令栏、菜单、文件对话框仍走原生。

## 产物与来源

| 项 | 值 |
| --- | --- |
| 上游前端 | `Dev/Typedown.Editor`（React 17 + CRA 5；Muya 内联在 `src/components/Muya`） |
| 构建 | `npm install --legacy-peer-deps` → `GENERATE_SOURCEMAP=false NODE_OPTIONS=--openssl-legacy-provider npx react-app-rewired build` |
| 产物 | 8.5 MB（主包 gzip 后 1.47 MB），落 `WebTools/typedown/`，随 csproj 的 `WebTools\**` 自动复制 |
| 版本 | 2026-12-05 的 `main`（`main.e348a58c.js`） |

## 桥接协议（`Services/TypedownBridge.cs`）

前端 `services/transport.ts` 只有三种包：

| 方向 | 包体 | 说明 |
| --- | --- | --- |
| 前端→宿主 | `{ type:'invoke', id, name, args }` | 请求；宿主回 `{ name: id, args: { code, data } }` |
| 前端→宿主 | `{ type:'diffmsg', diff, name, args, start, end }` | 变更片段，正文走这条 |
| 前端→宿主 | `{ type:'message', name, args }` | 单向通知 |
| 宿主→前端 | `{ name, args }` | `PostWebMessageAsString` |

宿主应答的方法 11 个：`GetSettings` `GetCurrentTheme` `GetStringResources` `ContentLoaded` `LoadImage` `ResizeTable` `SetClipboard` `OpenNewWindow` `UnhandledException` `ExportCallback` `PrintHTML`。

宿主主动推给前端的：`SetMarkdown`（`{ text, cursor, basePath }`）、`ThemeChanged`，
以及窗口功能用到的 `SettingsChanged`（源码 / 专注 / 打字机）、`Search` / `Find` / `Replace` / `SearchOpenChange`（查找替换）。

## 三条必须记住的坑

1. **字段名全小写**。上游宿主用 Newtonsoft 的 `CamelCaseNamingStrategy(true, true)`，前端按 `markdown` / `fontSize` / `editorAreaWidth` 解构。用 `System.Text.Json` 默认输出 PascalCase，编辑器就是空白一片。
2. **`diffmsg` 的 `args` 不是完整 JSON**。它是在 `JSON.stringify({text})` 结果上切出来的中间段，可能断在字符串中间。必须按「旧串 `[start,end)` 换成 args」先拼回整串再解析；拼错的表现是保存出来少字或乱码，且只在长文档连续输入时出现。
3. **主题字段大小写不一致**。前端对 `accentColor` 取小写 `r/g/b/a`、对 `background` 取大写 `R/G/B/A`。现在两套键都发，免得猜。

## 与旧实现的关系（2026-12-05 定）

- **Markdown 工具入口已整体换成工作台窗口**（`ToolDef.WindowType`）：导航、侧边栏、托盘、右键打开四处都指向 `MarkdownStudioWindow`。旧工具页 `MarkdownToolPage` 与旧写作窗 `MarkdownWindow` 不再有入口，代码留作退路。
- Typedown 版（本窗口）是第二条路，能力与工作台对齐：打开 / 保存 / 另存、导出文本 / HTML / PDF、复制纯文本、查找替换、源码模式 / 专注模式 / 打字机模式、全屏、拖放打开、Ctrl+S、未保存确认、行列计数。
- 查找替换的浮层在宿主、匹配在编辑器：`Search` 推查找词与选项，`Find { action: 'next' | 'prev' }` 跳下一个，`Replace { searchValue, value, opt: { isSingle } }` 替换；`SearchOpenChange` 通知编辑器搜索态开关。
- 源码 / 专注 / 打字机都是编辑器前端自己的开关，宿主只发 `SettingsChanged`，⛔ 不要自己实现一套。
- Ctrl+S 由 `NavigationCompleted` 后注入的 keydown 监听转成 `SaveRequested` 通知（前端不处理保存），宿主收到后走 `SaveAsync(false)`。
- 导出不依赖前端：HTML / PDF 仍走 `Core/MarkdownExport` + WebView2 `PrintToPdfAsync`。
- 存盘统一 CRLF，与旧窗口一致。
- 内存：WebView2 一页约 100 MB，`TrySuspendAsync` 在本项目稳定失败，所以窗口关闭时直接 `Close()`，不挂后台。

## 升级上游

1. 在 `E:\CSH-Typedown-Probe\Typedown` 里 `git pull`（或重新 clone）；
2. 按上面的命令重出 `Dev/Typedown/Resources/Statics`；
3. 整目录覆盖 `WebTools/typedown/`（保留 `LICENSE-Typedown.txt`）；
4. 若前端 `services/remote/common.ts` 的方法清单变了，`TypedownBridge` 同步补分支。
