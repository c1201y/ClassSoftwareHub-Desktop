using System;
using System.Collections.Generic;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>本地反代的白名单口径（v1.3 开发清单 06–07，2026-12-21）。</summary>
public static class LocalProxyPolicy
{
    /// <summary>随每个请求带的进程内令牌头（随机生成，重启即换）。</summary>
    public const string TokenHeader = "X-CSH-Proxy-Token";

    public const string FetchSegment = "fetch";

    /// <summary>只有 GitHub 一系的主机才允许作为原始目标。</summary>
    private static readonly string[] GithubHosts =
    {
        "github.com", "www.github.com", "api.github.com", "raw.githubusercontent.com",
        "codeload.github.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com",
    };

    /// <summary>转发、跟随重定向时允许落到的主机：GitHub 一系 + 线路候选（镜像 / 自建节点 / IP 直连）。</summary>
    private static readonly HashSet<string> HopHosts = BuildHopHosts();

    private static HashSet<string> BuildHopHosts()
    {
        var set = new HashSet<string>(GithubHosts, StringComparer.OrdinalIgnoreCase);
        foreach (var channel in GithubMirror.Channels)
        {
            if (Uri.TryCreate(channel.Prefix, UriKind.Absolute, out var mirror)) set.Add(mirror.Host);
        }
        if (Uri.TryCreate(GithubIpRelay.Base, UriKind.Absolute, out var relay)) set.Add(relay.Host);
        set.Add(GithubRoute.AcceleratorHost);
        return set;
    }

    public static bool IsAllowedTarget(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;
        return GithubHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>重定向目标必须重新过这一道：只要不是白名单里的主机就拒。</summary>
    public static bool IsAllowedHop(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;
        if (uri.IsLoopback) return false;
        return HopHosts.Contains(uri.Host);
    }

    /// <summary>资源类别：指标分桶、日志里只写它，不写 URL。</summary>
    public static string ResourceClass(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "other";
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;

        if (host is "raw.githubusercontent.com") return "raw";
        if (host is "api.github.com") return "api";
        if (host is "codeload.github.com") return "codeload";
        if (host is "objects.githubusercontent.com" or "github-releases.githubusercontent.com") return "objects";
        if (path.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase)) return "release";
        if (path.Contains("/archive/", StringComparison.OrdinalIgnoreCase)) return "archive";
        return "other";
    }

    public static string HostOf(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "?";
    }
}