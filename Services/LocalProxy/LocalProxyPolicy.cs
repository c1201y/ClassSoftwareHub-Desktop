using System;
using System.Collections.Generic;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>本地反代的白名单口径（v1.3 开发清单 06–07，2026-12-21）。</summary>
public static class LocalProxyPolicy
{
    /// <summary>路径里的固定段：/{token}/fetch。</summary>
    public const string FetchSegment = "fetch";

    /// <summary>
    /// 只有 GitHub 一系的主机才允许作为原始目标（2026-12-26 扩到整站浏览所需的页面与静态资源域）。
    /// ⛔ 不把 *.githubusercontent.com 整体放进来：只列白名单里真正会被网页或下载用到的那些主机。
    /// </summary>
    private static readonly string[] GithubHosts =
    {
        // 站点、接口与代码托管
        "github.com", "www.github.com", "api.github.com", "gist.github.com", "pages.github.com",
        "gist.githubusercontent.com",
        // 页面静态资源
        "github.githubassets.com", "support-assets.githubassets.com",
        // 图片 / 头像 / 用户上传 / 资源下载
        "raw.githubusercontent.com", "codeload.github.com", "objects.githubusercontent.com",
        "github-releases.githubusercontent.com", "release-assets.githubusercontent.com",
        "avatars.githubusercontent.com", "avatars0.githubusercontent.com", "avatars1.githubusercontent.com",
        "avatars2.githubusercontent.com", "avatars3.githubusercontent.com",
        "camo.githubusercontent.com", "user-images.githubusercontent.com",
        "private-user-images.githubusercontent.com", "media.githubusercontent.com",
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
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        return GithubHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>加速范围（白名单主机）：PAC 分流与技术说明共用这一份清单。</summary>
    public static IReadOnlyList<string> AllowedHosts => GithubHosts;

    /// <summary>主机是否在 GitHub 加速白名单内（全局加速的 CONNECT 目标校验用）。</summary>
    public static bool IsAllowedHost(string? host)
        => !string.IsNullOrEmpty(host) && GithubHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    /// <summary>重定向目标必须重新过这一道：只要不是白名单里的主机就拒。</summary>
    public static bool IsAllowedHop(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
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
        if (host is "objects.githubusercontent.com" or "github-releases.githubusercontent.com" or "release-assets.githubusercontent.com") return "objects";
        if (host is "github.githubassets.com" or "support-assets.githubassets.com"
            or "avatars.githubusercontent.com" or "avatars0.githubusercontent.com" or "avatars1.githubusercontent.com"
            or "avatars2.githubusercontent.com" or "avatars3.githubusercontent.com"
            or "camo.githubusercontent.com" or "user-images.githubusercontent.com"
            or "private-user-images.githubusercontent.com" or "media.githubusercontent.com")
            return "assets";
        if (path.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase)) return "release";
        if (path.Contains("/archive/", StringComparison.OrdinalIgnoreCase)) return "archive";
        if (host is "github.com" or "www.github.com" or "gist.github.com" or "pages.github.com" or "gist.githubusercontent.com")
            return "web";
        return "other";
    }

    public static string HostOf(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "?";
    }
}