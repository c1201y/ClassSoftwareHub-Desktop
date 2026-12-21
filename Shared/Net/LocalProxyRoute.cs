using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 本地反代的接入点（v1.3 开发清单 10，2026-12-21）。
///
/// 共享层这份代码要原样拷到 Win7 仓库，不能直接认识桌面版的 Services.LocalProxy；
/// 所以由桌面版在反代起来的时候把「把原始地址包成反代入口」的委托装在这里。
/// 没装（反代没开 / Win7 版）＝ 原地址不动，一切照旧走直连。
/// </summary>
public static class LocalProxyRoute
{
    /// <summary>原始地址 → 反代入口；不该走（不在白名单）或没开返回 null。</summary>
    public static Func<string, string?>? Wrap { get; set; }

    /// <summary>该走反代就返回反代入口，否则原样返回。不会抛异常。</summary>
    public static string Apply(string url)
    {
        if (Wrap is null || string.IsNullOrEmpty(url)) return url;
        try
        {
            var proxied = Wrap(url);
            return string.IsNullOrEmpty(proxied) ? url : proxied;
        }
        catch
        {
            return url;   // 反代入口拼不出来就当没开
        }
    }

    /// <summary>
    /// 候选列表里把反代入口插到最前面（没开就原样返回）。
    /// 反代自己会排线路链、全部失败回 502，调用方接着试后面的原候选 —— 就是「不可用时自动直连」。
    /// </summary>
    public static IReadOnlyList<DownloadCandidate> Prepend(string url, IReadOnlyList<DownloadCandidate> candidates)
    {
        var proxied = Apply(url);
        if (string.Equals(proxied, url, StringComparison.Ordinal)) return candidates;

        var list = new List<DownloadCandidate>(candidates.Count + 1) { DownloadCandidate.Direct(proxied) };
        list.AddRange(candidates);
        return list;
    }
}