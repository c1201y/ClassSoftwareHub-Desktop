using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Shared.Updating;

namespace ClassSoftwareHub.Desktop.Services.Updating;

/// <summary>
/// GitHub Releases 更新源。
/// · 正式版 = 「Latest」（非预发布）的 Release
/// · 预览版 = 打了「Pre-release」的 Release
/// 只读公开仓库，不需要令牌；带令牌时能拿到更高的接口配额（也顺便避免 60 次/小时的匿名限制）。
/// </summary>
public sealed class GitHubReleaseSource : IUpdateSource
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        SslOptions = global::ClassSoftwareHub.Shared.Platform.HttpTls.SslOptions(),   // Win7 默认不开 TLS 1.2
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private readonly string _owner;
    private readonly string _repo;
    private readonly string _apiBase;
    private readonly string? _token;

    /// <summary>
    /// 只认带这个前缀的 tag，认下来后**把前缀剥掉**再当成版本号。
    /// 空串 = 不隔离（<b>Win7 版独立成库后的当前状态</b>，见 <see cref="ShellConfig.UpdateTagPrefix"/>）。
    /// </summary>
    private readonly string _tagPrefix;

    public GitHubReleaseSource(string owner, string repo, string? token = null, string apiBase = "https://api.github.com", string tagPrefix = "")
    {
        _owner = owner?.Trim() ?? "";
        _repo = repo?.Trim() ?? "";
        _token = string.IsNullOrWhiteSpace(token) ? null : token!.Trim();
        _apiBase = string.IsNullOrWhiteSpace(apiBase) ? "https://api.github.com" : apiBase.TrimEnd('/');
        _tagPrefix = tagPrefix?.Trim() ?? "";
    }

    public string DisplayName => IsConfigured ? $"GitHub（{_owner}/{_repo}）" : "GitHub（未配置）";

    public bool IsConfigured => _owner.Length > 0 && _repo.Length > 0;

    public async Task<IReadOnlyList<UpdateRelease>> GetReleasesAsync(UpdateChannel channel, int max, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("尚未配置更新仓库（owner/repo）。");

        // ⚠️ per_page 拉满：本仓库目前只有 Win7 版自己的发布，正常用不满；
        //    但一次拉够总没坏处 —— 万一将来又跟别的发布线合库，拉太少会被别人的 Release 挤掉。
        var url = $"{_apiBase}/repos/{_owner}/{_repo}/releases?per_page=100";
        using var resp = await SendWithProxyFallbackAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"GitHub 接口返回 {(int)resp.StatusCode}：{Trim(body)}");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var list = new List<UpdateRelease>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (GetBool(item, "draft")) continue;

            var tag = GetString(item, "tag_name");
            if (tag.Length == 0) continue;

            // GitHub 那个「Pre-release」复选框 **和** tag 名里读出来的预发布，两者取或。
            // 只信复选框的话，发版时忘了勾 → `dv1.2.0-insider1.0` 会被当成正式版推给 stable 通道
            // 的所有用户，而界面还会把它标成"正式版"，客户端无从察觉。
            var prerelease = GetBool(item, "prerelease") || ReleaseTagRules.LooksPrerelease(tag);

            // 正式版通道：只要非预发布；预览版通道：预发布 + 正式版（预览用户也能跟上正式版）
            if (channel == UpdateChannel.Stable && prerelease) continue;

            // ── tag 前缀过滤（当前未启用）────────────────────────────
            // Win7 版用独立仓库，天然与 WinUI 版隔离，所以 UpdateTagPrefix 为空、
            // 这一段不生效。留着它是给「万一又得合库」留个挂点：届时填上前缀，
            // 本版就只认带前缀的 Release，认下来把前缀剥掉，下游拿到的还是 dv1.0.0 形状。
            if (_tagPrefix.Length > 0)
            {
                if (!tag.StartsWith(_tagPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                tag = tag[_tagPrefix.Length..];
            }

            var packages = ParsePackages(item);
            if (packages.Count == 0) continue;

            list.Add(new UpdateRelease(
                Tag: tag,
                Version: tag,
                Channel: prerelease ? UpdateChannel.Insider : UpdateChannel.Stable,
                Prerelease: prerelease,
                Notes: GetString(item, "body"),
                PublishedAt: ParseTime(GetString(item, "published_at")),
                Packages: packages));
        }

        // ⚠️ 先按版本号降序再截断：若先按发布时间 Take，近期补发的一批旧版本构建
        //    会把版本号最高的那条挤出列表，客户端回「已是最新」，用户永远收不到这次更新。
        return list
            .OrderByDescending(r => r.Version, new VersionTextComparer())
            .ThenByDescending(r => r.PublishedAt ?? DateTimeOffset.MinValue)
            .Take(max <= 0 ? 10 : max)
            .ToList();
    }

    // ── 请求（本地反代开着就先走它，连不上回直连） ──────────────

    private async Task<HttpResponseMessage> SendWithProxyFallbackAsync(string url, CancellationToken ct)
    {
        var proxied = LocalProxyRoute.Apply(url);
        if (string.Equals(proxied, url, StringComparison.Ordinal))
            return await SendOnceAsync(url, ct).ConfigureAwait(false);

        try
        {
            return await SendOnceAsync(proxied, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException || ex is TaskCanceledException))
        {
            AppLog.Warn("update", "本地反代不可用，回直连：" + ex.Message);
            return await SendOnceAsync(url, ct).ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        req.Headers.TryAddWithoutValidation("User-Agent", ShellConfig.AppName);
        if (_token is not null)
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token);

        return await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    // ── 资产挑选 ────────────────────────────────────────────────

    /// <summary>安装包候选名字（以后发版时按这个起名就能被自动识别）。</summary>
    private static readonly string[] InstallerHints = { "setup", "installer", "-install" };

    /// <summary>
    /// 安装包扩展名白名单。
    ///
    /// ⚠️ 白名单**不能加 ".zip"**：<see cref="PickInstallers"/> 里的 <c>portable</c> 过滤只挡名字里
    ///    带 "portable" 的 zip，其余 zip 会同时通过扩展名与 setup 两道过滤被选成主安装包。
    ///    而整个工程里**没有任何解压代码**，RunInstaller 只特判 .msi，其余全走 Inno 分支 →
    ///    CreateProcess 返回 ERROR_BAD_EXE_FORMAT，而 Process.Start 本身是成功的、不抛异常 →
    ///    应用照常退出、什么都没装、毫无提示。代码没有"解压 → 执行"的能力，就别把它当安装包候选。
    /// </summary>
    private static readonly string[] InstallerExts = { ".exe", ".msi" };

    private static List<UpdatePackage> ParsePackages(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return new List<UpdatePackage>();

        var all = new List<(string Name, Uri Url, long Size, string Sha256)>();
        foreach (var a in assets.EnumerateArray())
        {
            var name = GetString(a, "name");
            var url = GetString(a, "browser_download_url");
            if (name.Length == 0 || url.Length == 0) continue;

            // 资产名原样来自远端，而它随后会被拼成落盘路径（Path.Combine 遇根路径会丢掉基目录）、
            // 最后还会被执行 —— 所以在这里就拒绝掉路径穿越与非法文件名字符。
            // 同一份代码库里 ContentUpdater.ParseManifest 恰恰做了同样的校验，这里不能漏。
            if (!ReleaseTagRules.IsSafeAssetName(name)) continue;

            var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sv) ? sv : 0;
            var digest = GetString(a, "digest");   // 形如 "sha256:xxxx"（新版 API 才有）
            var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : "";

            // ⚠️ 别用裸 new Uri(url)：畸形 URL 会抛 UriFormatException 中止整次检查且不带上下文
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
            // 这个 URL 随后会被直接下载并执行，只认 http(s)
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) continue;

            all.Add((name, uri, size, sha));
        }

        var result = new List<UpdatePackage>();
        foreach (var (name, url, size, sha) in PickInstallers(all))
        {
            var md5 = FindMd5(all, name);
            result.Add(new UpdatePackage(name, url, size, sha, md5));
        }
        return result;
    }

    private static IEnumerable<(string Name, Uri Url, long Size, string Sha256)> PickInstallers(
        List<(string Name, Uri Url, long Size, string Sha256)> all)
    {
        var candidates = all
            .Where(a => InstallerExts.Any(e => a.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            .Where(a => !a.Name.Contains("checksum", StringComparison.OrdinalIgnoreCase))
            .Where(a => SlimRank(a.Name) != 2)
            .Where(a => !a.Name.Contains("portable", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // 优先带 setup/installer 关键词的；没有就用全部候选
        var prefer = candidates
            .Where(a => InstallerHints.Any(h => a.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var pool = prefer.Count > 0 ? prefer : candidates;

        // ⚠️ 先按当前进程架构匹配文件名：一个 Release 同时上传 x64/x86/arm64 时，
        //    按体积最大挑会下到装不上的那个。体积只作为同架构组内的次级判据。
        var current = CurrentArch();
        var sameArch = pool
            .Where(a => ArchOf(a.Name) == current)
            .OrderBy(a => SlimRank(a.Name))                // 2026-12-06：瘦包优先（本机装不了则靠后）
            .ThenByDescending(a => a.Size)
            .ToList();
        if (sameArch.Count > 0) return sameArch;

        // 没有标明架构的单架构发布：优先于「明确是别的架构」的包
        var neutral = pool
            .Where(a => ArchOf(a.Name) == PkgArch.Unknown)
            .OrderBy(a => SlimRank(a.Name))
            .ThenByDescending(a => a.Size)
            .ToList();
        if (neutral.Count > 0) return neutral;

        // 只剩别的架构的包：退回体积最大者（至少比随机挑一个好）
        return pool.OrderByDescending(a => a.Size).Take(1);
    }

    /// <summary>
    /// 是不是「不含运行时」的瘦包（2026-12-06）。
    ///
    /// <para>
    /// 同一个版本可能同时上传含运行时与不含运行时两份安装包。更新场景下**优先下瘦包**
    /// —— 省一次 40 MB 下载。但不能无脑优先：瘦包要求本机已经装好 .NET 10 基础运行时、
    /// Windows App Runtime 2.5+ 与 VC++ x64 运行库，缺了就成"更新完打不开"。所以这里还要过一道
    /// <see cref="SlimPackageGate"/>，本机跑不了就不优先（排序自然回到完整包）。
    /// </para>
    /// <para>
    /// Release 里只有完整包时（比如只发了一个包），排序同样自然回到完整包。
    /// </para>
    /// <para>认的是文件名里的 <c>-slim</c>；打包脚本按这个约定命名，两边必须一致。</para>
    /// </summary>
    private static int SlimRank(string name)
    {
        if (!name.Contains("-slim", StringComparison.OrdinalIgnoreCase)) return 1;

        // 瘦包本身排前面；本机装不了就排后面（等于放弃它，选完整包）。
        // 原因写进日志：用户反馈「怎么老是下完整包」时，一眼就能看出是缺 .NET 还是缺 VC++。
        var decision = SlimPackageGate.Explain();
        if (!decision.Ready)
        {
            AppLog.Info("update", "放弃瘦包：" + decision.Reason);
            return 2;
        }

        return 0;
    }

    private enum PkgArch { Unknown, X86, X64, Arm64 }

    /// <summary>从文件名识别目标架构；识别不出按 Unknown（单架构发布）。</summary>
    private static PkgArch ArchOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("arm64") || n.Contains("aarch64")) return PkgArch.Arm64;
        if (n.Contains("x64") || n.Contains("x86_64") || n.Contains("x86-64")
            || n.Contains("amd64") || n.Contains("win64")) return PkgArch.X64;
        if (n.Contains("x86") || n.Contains("win32") || n.Contains("i386") || n.Contains("i686"))
            return PkgArch.X86;
        return PkgArch.Unknown;
    }

    /// <summary>当前进程架构（WOW64 下为 X86）。</summary>
    private static PkgArch CurrentArch() => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => PkgArch.Arm64,
        System.Runtime.InteropServices.Architecture.X64 => PkgArch.X64,
        System.Runtime.InteropServices.Architecture.X86 => PkgArch.X86,
        _ => PkgArch.Unknown,
    };

    /// <summary>找 MD5：同名的 &lt;安装包&gt;.md5，或常见的校验文件里的一行。</summary>
    private static string FindMd5(List<(string Name, Uri Url, long Size, string Sha256)> all, string installerName)
    {
        // 1) **同名 sidecar**（<安装包>.md5）：最精确，必须排在最前面。
        //    若排在"通用校验文件"后面，发版脚本同时上传安装包和便携包各自的 .md5 时，
        //    FirstOrDefault 拿到的可能是**便携包**的哈希 → 校验永远 mismatch。
        var side = all.FirstOrDefault(a =>
            a.Name.Equals(installerName + ".md5", StringComparison.OrdinalIgnoreCase));
        if (side.Name is not null) return "asset:" + side.Url;

        // 2) 独立的 checksums.md5 / MD5SUMS 之类：记下 URL，下载后解析（这里先返回 URL，由 UpdateService 解析）
        foreach (var marker in new[] { "checksum", "md5" })
        {
            // 别捡到**别人**的 sidecar —— 那份哈希记的是另一个文件
            var file = all.FirstOrDefault(a =>
                a.Name.Contains(marker, StringComparison.OrdinalIgnoreCase) && !IsSidecarOfOther(a.Name, all));
            if (file.Name is not null) return "asset:" + file.Url;
        }

        return "";
    }

    /// <summary>这个 <c>.md5</c> 是不是同 Release 里**另一个真实资产**的 sidecar（那就不是我们要的那份）。</summary>
    private static bool IsSidecarOfOther(
        string name, List<(string Name, Uri Url, long Size, string Sha256)> all)
    {
        if (!name.EndsWith(".md5", StringComparison.OrdinalIgnoreCase)) return false;
        var owner = name[..^".md5".Length];
        return all.Any(a => string.Equals(a.Name, owner, StringComparison.OrdinalIgnoreCase));
    }

    // ── 小工具 ──────────────────────────────────────────────────

    private static string GetString(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool GetBool(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? ParseTime(string iso) =>
        DateTimeOffset.TryParse(iso, out var t) ? t : null;

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "…";
}
