using System;
using System.Collections.Generic;
using System.Net.Http;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Shared;

/// <summary>
/// 共享层需要用到的宿主能力。**默认实现已经内置**，正常情况下两个仓库都不需要自己实现。
///
/// <para>
/// 为什么还要留接口：授权弹窗、进度回调这类"必须由界面层做"的事，桌面用
/// <c>ContentDialog</c>、Win7 用 Avalonia 窗口，没法共用。需要替换行为的仓库调一次
/// <see cref="Use"/> 装上自己的实现；不做这件事的仓库一行都不用写。
/// </para>
///
/// <para>
/// ⛔ 不要往这个接口里加"顺手能用"的东西 —— 能用默认实现的就不要加成员。
/// </para>
/// </summary>
public interface ISharedHost
{
    /// <summary>普通日志。默认走 <c>AppLog.Info</c>。</summary>
    void Info(string module, string message);

    /// <summary>警告日志。默认走 <c>AppLog.Warn</c>。</summary>
    void Warn(string module, string message);

    /// <summary>自建后端入口清单，已按「上次成功优先」排好序。</summary>
    IReadOnlyList<string> Endpoints();

    /// <summary>
    /// 建一个网络处理器。默认走共享层的 <see cref="Platform.HttpTls"/>
    /// （Win7 必须显式 TLS 1.2；Win10/11 指定同一集合无副作用）。
    /// ⛔ 返回的是**未套鉴权中间件**的处理器，共享层不做授权。
    /// </summary>
    HttpMessageHandler CreateHandler();

    /// <summary>历史设备码（授权令牌绑定的那个）。只在硬件信号全取不到时退回它。</summary>
    string LegacyDeviceCode { get; }
}

/// <summary>
/// 共享层宿主入口。默认绑定两个仓库同名同签名的公共类型，因此**无需初始化**。
/// </summary>
public static class SharedHost
{
    private static ISharedHost _current = new DefaultHost();

    public static ISharedHost Current => _current;

    /// <summary>
    /// 记录一个原先被空白 catch 吞掉的异常（共享层版，2026-12-19）。
    /// 只依赖 <see cref="ISharedHost.Warn"/>，两个仓库的宿主都有，不引入新契约。
    /// </summary>
    public static void Swallow(string module, string site, Exception ex)
    {
        try { Current.Warn(module, $"{site} 已忽略异常：{ex.GetType().Name}: {ex.Message}"); }
        catch { /* 日志自身失败不再升级 */ }
    }

    /// <summary>装上自定义宿主（只在需要替换默认行为时调；例如换授权弹窗实现）。</summary>
    public static void Use(ISharedHost host)
    {
        if (host is null) throw new ArgumentNullException(nameof(host));
        _current = host;
    }

    /// <summary>回到默认宿主（测试用）。</summary>
    public static void Reset() => _current = new DefaultHost();

    /// <summary>
    /// 鉴权中间件的包装器。**两个仓库的类名不同**（桌面 <c>AuthHandler</c>、Win7
    /// <c>ClientAuthHandler</c>），所以由各仓库在启动时用一行代码装进来：
    /// <code>SharedHost.AuthWrapper = h => new AuthHandler(h);</code>
    ///
    /// <para>
    /// 为什么用委托而不是再加一个接口成员：只有一件事不同，且它必须由仓库自己的类型构造。
    /// 委托让共享层不需要认识任何一个鉴权类，仓库也只需要一行。
    /// </para>
    /// </summary>
    public static Func<HttpMessageHandler, HttpMessageHandler>? AuthWrapper { get; set; }

    /// <summary>
    /// 把一段界面更新送回 UI 线程执行。**必须由各仓库在启动时（UI 线程）装一次** ——
    /// 桌面用 <c>DispatcherQueue.TryEnqueue</c>、Win7 用 <c>Dispatcher.UIThread.Post</c>，
    /// 这两个类型共享层不认识。
    ///
    /// <para>
    /// 默认实现是**直接同步执行**，只适合"调用点本来就在 UI 线程"的场合。
    /// 后台线程（例如喊话轮询）不装它就会跨线程操作界面。
    /// </para>
    ///
    /// <para>
    /// ⛔ 装配时要**当场抓**调度器再闭包捕获。桌面的
    /// <c>DispatcherQueue.GetForCurrentThread()</c> 在后台线程返回 null，写在委托内部等于永远拿不到。
    /// </para>
    /// </summary>
    public static Action<Action> UiPost { get; set; } = static action => action();

    /// <summary>
    /// 建一个**带鉴权**的客户端：受保护接口（投稿 / 回声洞 / 上传签名 / 喊话）都用它。
    /// 内层是共享层的 TLS 处理器，外层套 <see cref="AuthWrapper"/>。
    /// </summary>
    /// <param name="timeoutSeconds">0 表示不限时（由调用方用取消令牌控制）。</param>
    public static HttpClient CreateApiClient(int timeoutSeconds)
    {
        var inner = Platform.HttpTls.Handler();
        var handler = AuthWrapper is null ? inner : AuthWrapper(inner);
        return new HttpClient(handler)
        {
            Timeout = timeoutSeconds > 0 ? TimeSpan.FromSeconds(timeoutSeconds) : Timeout.InfiniteTimeSpan,
        };
    }


    /// <summary>
    /// 默认宿主：直接调两个仓库都有的类型。
    ///
    /// <para>
    /// 依赖的类型（两边同名、同命名空间、同签名，改名必须两边同时改）：
    /// <c>Core.AppLog</c>、<c>Core.ShellConfig.OrderedSubmitEndpoints()</c>、
    /// <c>Services.DeviceFingerprint.Value</c>、共享层 <c>Platform.HttpTls</c>。
    /// </para>
    /// </summary>
    private sealed class DefaultHost : ISharedHost
    {
        public void Info(string module, string message) => AppLog.Info(module, message);

        public void Warn(string module, string message) => AppLog.Warn(module, message);

        public IReadOnlyList<string> Endpoints() => ShellConfig.OrderedSubmitEndpoints();

        // 显式写全名：Win7 仓库自己那份 Core.HttpTls 还在时，导入两边也不会歧义
        public HttpMessageHandler CreateHandler() => Platform.HttpTls.Handler();

        public string LegacyDeviceCode => DeviceFingerprint.Value;
    }
}
