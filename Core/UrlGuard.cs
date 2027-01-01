using System;
using System.Net;
using System.Net.Sockets;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>判断一个地址是不是指向本机或内网：用于拒绝那些不该被当成公网资源去取的地址。</summary>
public static class UrlGuard
{
    public static bool IsPublicHttp(string? value, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            reason = "地址无效";
            return false;
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = "只支持 http/https";
            return false;
        }

        var host = uri.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            reason = "地址指向本机";
            return false;
        }
        if (IPAddress.TryParse(host, out var ip) && !IsPublic(ip))
        {
            reason = "地址指向本机或内网";
            return false;
        }
        return true;
    }

    /// <summary>地址是不是本机回环（http 只在这些地址上才允许，用于本地模型）。</summary>
    public static bool IsLoopbackHttp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(uri.Host, out var ip)
               && (IPAddress.Loopback.Equals(ip) || IPAddress.IPv6Loopback.Equals(ip));
    }

    internal static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) return IsPublic(ip.MapToIPv4());
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Loopback.Equals(ip) || IPAddress.IPv6Any.Equals(ip)) return false;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xe0) != 0x20) return false;
            if (b[0] == 0xfe && (b[1] & 0xc0) == 0x80) return false;
            return true;
        }

        var bytes = ip.GetAddressBytes();
        if (bytes.Length != 4) return false;
        if (bytes[0] == 10 || bytes[0] == 127 || bytes[0] == 0) return false;
        if (bytes[0] == 169 && bytes[1] == 254) return false;
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return false;
        if (bytes[0] == 192 && bytes[1] == 168) return false;
        if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) return false;
        if (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0) return false;
        if (bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19)) return false;
        if (bytes[0] >= 224) return false;
        return true;
    }
}
