using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 自建节点请求认证头的注入口（v1.3 开发清单 09）。
/// 协议（header 名、签名算法、时钟偏差、密钥）还没定，这里只留位置，不猜算法。
/// </summary>
public interface IAcceleratorAuth
{
    IReadOnlyList<KeyValuePair<string, string>>? HeadersFor(Uri target);
}

public sealed class NullAcceleratorAuth : IAcceleratorAuth
{
    public IReadOnlyList<KeyValuePair<string, string>>? HeadersFor(Uri target) => null;
}

public sealed class FixedAcceleratorAuth : IAcceleratorAuth
{
    private readonly IReadOnlyList<KeyValuePair<string, string>> _headers;

    public FixedAcceleratorAuth(IReadOnlyList<KeyValuePair<string, string>> headers) => _headers = headers;

    public IReadOnlyList<KeyValuePair<string, string>>? HeadersFor(Uri target) => _headers;
}

/// <summary>
/// 只给自建节点、只在 HTTPS 上附加认证头；公益镜像、GitHub 源一律不带。
/// </summary>
public static class AcceleratorAuth
{
    public static IAcceleratorAuth Current { get; set; } = new NullAcceleratorAuth();

    public static IAcceleratorAuth Fixed(IReadOnlyList<KeyValuePair<string, string>> headers) => new FixedAcceleratorAuth(headers);

    public static IReadOnlyList<KeyValuePair<string, string>>? Resolve(Uri? target)
    {
        if (target is null) return null;
        if (target.Scheme != Uri.UriSchemeHttps) return null;
        if (!string.Equals(target.Host, GithubRoute.AcceleratorHost, StringComparison.OrdinalIgnoreCase)) return null;
        return Current.HeadersFor(target);
    }

    public static void Apply(System.Net.Http.HttpRequestMessage request)
    {
        if (request.RequestUri is null) return;
        var headers = Resolve(request.RequestUri);
        if (headers is null) return;
        foreach (var pair in headers)
        {
            if (pair.Key.Length == 0) continue;
            request.Headers.Remove(pair.Key);
            request.Headers.TryAddWithoutValidation(pair.Key, pair.Value ?? "");
        }
    }
}