using System.Net.Security;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 软件加速本地反代不终止浏览器 TLS（只走 /fetch 明文回环入口）；
/// 全局加速已改为由单独提权的辅助进程处理 80/443，这里的 CONNECT 入口不再需要证书。
/// </summary>
internal static class LocalProxyCertificateAuthority
{
    public static SslStreamCertificateContext? GetServerContext(string host) => null;
}
