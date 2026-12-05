# Shared —— 两版共用代码层

这个目录里的文件**必须逐字一致地存在于两个仓库**：

| 仓库 | 路径 | 目标框架 |
|---|---|---|
| 桌面版（WinUI 3 / Win10） | `Shared/` | `net10.0-windows10.0.26100.0` |
| Win7 移植版（Avalonia） | `src/Shared/` | `net6.0-windows7.0` |

两边同一份源码、同一命名空间（`ClassSoftwareHub.Shared.*`），**不需要任何适配器或初始化**。

## 为什么能原样共用

Win7 移植时保留了 `RootNamespace = ClassSoftwareHub.Desktop`，所以两个仓库里下列类型同名、同命名空间、同签名：

`Core.AppLog`（`Info` / `Warn` / `Catch` / `Size` 等）、`Core.ShellConfig`（`OrderedSubmitEndpoints()` /
`UpdateRepoOwner` / `UpdateRepoName` / `UpdateTagPrefix`）、`Services.DeviceFingerprint.Value`、
`Core.AppPaths`、`Core.ServiceEndpoints`。

共享层直接调它们，编译两边都过。平台差异不靠注入，靠**同一个文件里的 `#if`**：

```csharp
#if WINDOWS10_0_17763_0_OR_GREATER
    // 桌面：直接调 WinRT 的 SystemIdentification
#else
    // Win7 的 net6.0-windows7.0 没有这段投影，编译期整段消失，走注册表路径
#endif
```

TLS 也一样：`Platform/HttpTls` 按系统版本给协议集合（Win11 加 TLS 1.3，其余只开 TLS 1.2），
两个仓库调同一个 `HttpTls.Handler()`。

## 硬约束

1. **零 UI 依赖**：不引用 `Microsoft.UI.Xaml`、`Avalonia.*`；WinRT 只能在 `#if` 分支里出现。
2. **只用上面的冻结类型清单**：清单外的仓库内部类型一律不许引用。清单要加东西，先确认两边同名同签名。
3. **语言与 BCL 取交集**：`net6.0` + C# 10。桌面版不要在这层用 `required`、primary constructor、
   集合表达式 `[..]`、`field` 关键字。
4. **命名空间分两种，别混**：
   - 基础设施（`SharedHost`、`Platform/*`、`Backend/*`、`Updating/*`）用 `ClassSoftwareHub.Shared.*`；
   - **从两个仓库收编的联网后端**沿用原命名空间（`ClassSoftwareHub.Desktop.Core` / `.Services`），
     这样两边的调用点**一行都不用改**，只需删掉各仓库里的原文件。类型全工程只保留一份。
5. **改完两边都要编译**，任一边编不过不算完成。

### 冻结 API —— 清单外一律不许调

共享层允许调用的仓库内部类型，**只有下面这些成员**。它们两边必须同签名，任一边改了这里要同步改回去。

| 类型 | 允许调用的成员 |
|---|---|
| `Core.AppLog` | `Debug` / `Info` / `Warning` / `Error` / `Exception` / `Begin` / `Step` / `Done` / `Fail` / `Warn` / **`Catch`** / `Secs` / `Size` |
| `Core.ShellConfig` | `OrderedSubmitEndpoints()`、`RememberSubmitEndpoint()`、`ShellVersion`、`UpdateRepoOwner`、`UpdateRepoName`、`UpdateToken`、**`UpdateTagPrefix`** |
| `Core.AppPaths` | `DataDir` |
| `Core.ServiceEndpoints` | 见该文件（已收编，实际在 `Shared/Core/`） |
| `Services.DeviceFingerprint` | `Value`、**`LegacyValue`**、**`Matches(string?)`** —— 已收编，实际在 `Shared/Backend/` |
| `Views.AnnounceWindow` | `Show(AnnounceMessage, bool quiet, bool speak)` —— **唯一允许共享层引用的界面类型** |

> `AppLog.Catch`（可降级失败、不带堆栈）与 `ShellConfig.UpdateTagPrefix`（桌面留空、Win7 用于区分 tag）
> 是 2026-12-05 收编 `Updating/*` 时为对齐 API 补进桌面版的，两边现在都有。
>
> `Views.AnnounceWindow` 是共享层 `AnnounceService` 的落点：两边同名同签名，直接调即可；
> 但这也是唯一一处，别把它当先例 —— 新的界面交互一律走 `SharedHost` 的委托。

## 需要替换行为时

`SharedHost.Use(ISharedHost)` 只在"必须由界面层做"的地方用 —— 例如授权弹窗：共享层发事件，
桌面用 `ContentDialog`、Win7 用 Avalonia 窗口各自订阅。**不替换就用默认宿主，一行都不用写。**

接口刻意只有四项（日志、入口清单、处理器工厂、历史设备码）。能用默认实现的不要加成员。

另外两个**不由接口承载**的单点接缝，各仓库在启动时各写一行：

| 接缝 | 桌面 | Win7 |
|---|---|---|
| `SharedHost.AuthWrapper` | `inner => new AuthHandler(inner)` | `inner => new ClientAuthHandler { InnerHandler = inner }` |
| `SharedHost.UiPost` | `DispatcherQueue.TryEnqueue`（⛔ 当场抓 queue 再闭包捕获） | `Dispatcher.UIThread.Post` |

`UiPost` 不装时是**同步直接执行**，后台线程用它跨线程改界面会崩 —— 有后台回 UI 的路径就必须装。

## 同步

```bash
node tools/sync-shared.mjs --check   # 只比对，有漂移退出码非 0（可挂 CI）
node tools/sync-shared.mjs --apply   # 把源目录覆盖到目标目录（只写不删）
```

默认目标 `E:/ClassSoftwareHub-Win7/src/Shared`，换机器用 `--target` 覆盖。
