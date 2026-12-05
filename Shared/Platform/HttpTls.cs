using System.Net;
using System.Net.Http;
using System.Security.Authentication;

namespace ClassSoftwareHub.Shared.Platform;

/// <summary>
/// 全工程统一的 TLS 配置 —— 两个版本共用同一份。
///
/// <para>
/// Win7 的 Schannel **默认不协商 TLS 1.2**（要装补丁并改注册表才默认开）。.NET 的
/// <c>HttpClient</c> 走系统默认协议，未打补丁的教室机上 GitHub 与自家接口全部握手失败，
/// 表现是「检查更新永远网络错误」「投稿永远失败」，日志里只有一句 SSL 错误。
/// 显式指定协议集合即可解决；Win10/11 上指定同一集合没有副作用。
/// </para>
///
/// <para>
/// ⛔ 不要用 <c>ServicePointManager.SecurityProtocol</c>：.NET Core 上已废弃且不保证生效。
/// </para>
///
/// <para>
/// TLS 1.3 只在 Win11 / Server 2022 的 Schannel 上有；在 Win7/8/10 的协议列表里写上它，
/// 握手会直接失败。所以按系统分档，不一股脑全开。
/// </para>
/// </summary>
public static class HttpTls
{
    /// <summary>本机可用的协议集合：TLS 1.2，Win11 上再加 TLS 1.3。</summary>
    public static SslProtocols Protocols =>
        OsInfo.IsWindows11 ? SslProtocols.Tls12 | SslProtocols.Tls13 : SslProtocols.Tls12;

    /// <summary>
    /// 给 <see cref="System.Net.Security.SslClientAuthenticationOptions"/> 用的 SSL 选项。
    /// <c>SocketsHttpHandler</c> 与需要自定义 <c>ConnectCallback</c> 的场合走这个，
    /// <c>HttpClientHandler</c> 没有对应属性，见 <see cref="Handler"/>。
    /// </summary>
    public static System.Net.Security.SslClientAuthenticationOptions SslOptions()
        => new() { EnabledSslProtocols = Protocols };

    /// <summary>默认处理器：跟随重定向、按需解压、显式协议集合。</summary>
    public static HttpClientHandler Handler(bool allowRedirect = true, bool decompress = false,
                                            int maxConnectionsPerServer = 0)
        => new()
        {
            AllowAutoRedirect = allowRedirect,
            AutomaticDecompression = decompress ? DecompressionMethods.All : DecompressionMethods.None,
            MaxConnectionsPerServer = maxConnectionsPerServer > 0 ? maxConnectionsPerServer : int.MaxValue,
            SslProtocols = Protocols,
        };

    /// <summary>日志与排障用的一行说明。</summary>
    public static string Describe()
        => (Protocols & SslProtocols.Tls13) != 0
            ? "TLS 1.2 + 1.3（显式启用）"
            : "TLS 1.2（显式启用，兼容 Win7）";
}
