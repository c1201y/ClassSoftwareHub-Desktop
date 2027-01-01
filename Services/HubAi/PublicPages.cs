using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.HubAi;

internal static class PublicPages
{
    internal static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || !addresses.All(UrlGuard.IsPublic))
                throw new HttpRequestException("该地址不属于可访问的公网地址。");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    };

    internal static async Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, CancellationToken ct,
        Func<Uri,bool>? proxyRequired = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        for (int hop = 0; ; hop++)
        {
            if (!UrlGuard.IsPublicHttp(uri.AbsoluteUri, out _) || uri.UserInfo.Length > 0 ||
                proxyRequired?.Invoke(uri) == true)
                throw new HttpRequestException("此地址或代理配置无法确认公网目标。");
            var response = await client.GetAsync(uri, deadline.Token).ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
            {
                if (hop >= 4 || response.Headers.Location is not { } next)
                    throw new HttpRequestException("重定向无效或过多。");
                var target = new Uri(uri, next);
                if (uri.Scheme == Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttps)
                    throw new HttpRequestException("不接受降级重定向。");
                uri = target;
            }
        }
    }
}
