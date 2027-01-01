using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Shared.Updating;

namespace ClassSoftwareHub.Desktop.Services.Updating;

/// <summary>下载下来的包校验不过。</summary>
public sealed class ChecksumMismatchException : Exception
{
    /// <summary>哪个算法没过（"MD5" / "SHA256"）。</summary>
    public string Kind { get; }

    /// <summary>发布方给出的期望值。</summary>
    public string Expected { get; }

    /// <summary>这条线路上实际下到的值。</summary>
    public string Actual { get; }

    /// <param name="hint">可选：给用户看的一句处置建议（接在冒号那句后面）。</param>
    public ChecksumMismatchException(string algorithm, string expected, string actual, string? hint = null)
        : base($"{algorithm} 校验不通过：期望 {expected}，实际 {actual}"
               + (string.IsNullOrEmpty(hint) ? "" : $"。{hint}"))
    {
        Kind = algorithm;
        Expected = expected;
        Actual = actual;
    }
}

/// <summary>
/// 发布未提供任何可用校验值：既无 <c>.md5</c> 资产，接口也未返回 SHA256。
///
/// ⚠️ 界面承诺「校验通过后方可安装」。未提供校验值时必须中止更新，
///    绝不允许执行未校验的安装包。正常发布的版本均附带 <c>.md5</c>
///    （由发版脚本 <c>tools/publish-release-win7.mjs</c> 生成上传），不应触发此异常。
/// </summary>
public sealed class MissingChecksumException : Exception
{
    public MissingChecksumException(string message) : base(message) { }
}

/// <summary>下载完成后的结果（含实际算出来的校验值）。</summary>
public sealed record DownloadedPackage(string FilePath, string Md5, string Sha256, bool Verified, string VerifyNote);

/// <summary>
/// 更新流程编排：查 → 下 → 校验 → 装。
/// 只管"怎么更新"，不管"从哪儿拿"（那是 IUpdateSource 的事）。
/// </summary>
public sealed class UpdateService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        SslOptions = global::ClassSoftwareHub.Shared.Platform.HttpTls.SslOptions(),   // Win7 默认不开 TLS 1.2，必须显式指定
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,   // 下载大文件不设总超时，靠 CancellationToken 控制
    };

    public IUpdateSource Source { get; }

    public UpdateService(IUpdateSource source) => Source = source;

    /// <summary>建一个默认更新源（GitHub，仓库地址从 ShellConfig 读；没配的话 IsConfigured = false）。</summary>
    public static UpdateService CreateDefault() => new(new GitHubReleaseSource(
        ShellConfig.UpdateRepoOwner,
        ShellConfig.UpdateRepoName,
        ShellConfig.UpdateToken,
        tagPrefix: ShellConfig.UpdateTagPrefix));

    // ── 查 ────────────────────────────────────────────────────

    public async Task<UpdateCheckResult> CheckAsync(UpdateChannel channel, string currentVersion, CancellationToken ct = default)
    {
        if (!Source.IsConfigured)
        {
            AppLog.Warn("update", "检查更新｜结果=跳过｜原因=未配置更新源");
            return UpdateCheckResult.None("尚未配置更新源，暂时无法检查更新。");
        }

        var ch = UpdateChannels.ToDisplay(channel);
        AppLog.Begin("update", $"检查更新｜通道={ch}｜当前版本={currentVersion}");

        // ⚠️ 记完日志**原样抛出**（不改这里的行为）：调用方本来就靠异常来区分
        //    "网络不通"和"已是最新"，把它吞成 None 会让界面误报"已是最新"。
        IReadOnlyList<UpdateRelease> releases;
        try
        {
            releases = await Source.GetReleasesAsync(channel, 10, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Fail("update", ex, $"检查更新失败｜通道={ch}");
            throw;
        }

        if (releases.Count == 0)
        {
            AppLog.Step("update", $"检查更新｜结果=无发布｜通道={ch}");
            return UpdateCheckResult.None($"{ch} 通道下暂时还没有发布。");
        }

        var comparer = new VersionTextComparer();
        var newest = releases.OrderByDescending(r => r.Version, comparer).First();

        if (!VersionCompare.IsNewer(newest.Version, currentVersion))
        {
            AppLog.Step("update", $"检查更新｜结果=已是最新｜最新发布={newest.Tag}｜通道内发布数={releases.Count}｜通道={ch}");
            return UpdateCheckResult.None($"已是最新（{ch} 通道）。");
        }

        // 回滚记录挡住的那一版直接跳过（2026-12-13）。
        // 那台机器上这个包装上去起不来、靠本地缓存回滚过；不挡就会「更新→坏→回滚→再更新」无限循环。
        // ⚠️ 只挡**恰好这一版**：换个版本号（修好了）照常提示更新。
        var blocked = RollbackCache.ReadBlockedVersion();
        if (!string.IsNullOrEmpty(blocked))
        {
            if (VersionCompare.Compare(blocked, currentVersion) == 0)
            {
                // 当前就跑在"被挡"的版本上 ⇒ 说明运行库已经补齐、它其实能用：记录作废
                RollbackCache.ClearBlockMarker();
                AppLog.Info("update", $"回滚记录作废｜当前版本={currentVersion} 已能正常运行");
            }
            else if (RollbackCache.ShouldBlock(blocked, newest.Version, RollbackCache.ReadPreferFullVersion()))
            {
                AppLog.Warn("update",
                    $"检查更新｜结果=跳过｜原因=该版本在本机曾无法运行（已回滚）｜被挡版本={blocked}｜通道={ch}");
                return UpdateCheckResult.None(
                    $"检测到 {blocked}，但这个版本在这台电脑上无法运行，已自动跳过。后续版本仍会正常提示。");
            }
        }

        // 选包：把本机状态（形态、运行库、本版本标记）落成一份有序候选清单（2027-01-01）。
        // 清单为空 = 发布里缺本机需要的包型（如只有瘦包而本机跑不了）——
        // 必须如实说明原因，不能当成「已是最新」。
        var prepared = UpdateSelection.Apply(newest, UpdateSelection.Capture(currentVersion), log: true);
        if (prepared.Packages.Count == 0)
        {
            AppLog.Warn("update",
                $"检查更新｜结果=暂无可用安装包｜版本={newest.Tag}｜原因=发布未提供完整安装包或本机不能用瘦包｜通道={ch}");
            return UpdateCheckResult.None(
                $"发现新版本 {newest.Tag}，但本次发布没有可供本机使用的完整安装包，暂时无法自动更新。");
        }

        AppLog.Done("update", $"检查更新｜结果=发现新版本｜新版本={newest.Tag}｜当前版本={currentVersion}｜通道={ch}");
        return new UpdateCheckResult(true, prepared, $"发现新版本 {newest.Tag}（{ch} 通道）");
    }

    /// <summary>
    /// 拉历史版本（新的在前），给「回滚」用，最多 max 条；<b>按用户所在通道过滤</b>：
    /// 正式版通道只列正式版，预览版通道才连预览版（Beta）一起列。
    /// 回滚不校验版本高低，用户点哪个装哪个。
    /// </summary>
    public async Task<IReadOnlyList<UpdateRelease>> GetHistoryAsync(UpdateChannel channel, int max = 20, CancellationToken ct = default)
    {
        if (!Source.IsConfigured) return Array.Empty<UpdateRelease>();

        // Source 那边已经按通道过滤过：Stable 会跳过 prerelease，Insider 则两种都收。
        var releases = await Source.GetReleasesAsync(channel, max, ct);

        var comparer = new VersionTextComparer();
        // 历史版本（版本记录 / 仓库回滚）也按同一套规则筛候选：旧版本不做完整包→瘦包迁移，
        // 本机跑不了瘦包的只留完整包。只采样一次，避免对上百条发布反复扫运行库。
        var context = UpdateSelection.Capture(ShellConfig.ShellVersion);
        return releases
            .GroupBy(r => r.Tag, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(r => UpdateSelection.Apply(r, context))
            .OrderByDescending(r => r.Version, comparer)
            .ThenByDescending(r => r.PublishedAt ?? DateTimeOffset.MinValue)
            .Take(max)
            .ToList();
    }

    // ── 下 + 校验 ─────────────────────────────────────────────

    /// <summary>
    /// 下载安装包并校验。校验优先级：MD5 → SHA256（GitHub digest）。
    /// <list type="bullet">
    /// <item>校验不过 → 删掉文件并抛 <see cref="ChecksumMismatchException"/>；</item>
    /// <item><b>一个校验值都拿不到 → 抛 <see cref="MissingChecksumException"/>，绝不返回"未校验"的包</b>
    /// （界面上承诺的是「校验通过后方可安装」）。</item>
    /// </list>
    /// </summary>
    public async Task<DownloadedPackage> DownloadAndVerifyAsync(
        UpdatePackage package, string destinationFile, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        EnsureInsideUpdatesDir(destinationFile);
        Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);

        // ── 先取得校验值，再开始下载大文件 ─────────────────────────
        // ① 无任何校验值 → 立即拒绝，不执行未校验的安装包；
        // ② 校验文件即时拉取，取不到则中止本次更新，不允许降级为跳过校验。
        var expectedSha = package.Sha256 ?? "";
        string expectedMd5;
        try
        {
            expectedMd5 = await ResolveMd5Async(package, ct);
        }
        catch (MissingChecksumException) when (expectedSha.Length > 0)
        {
            // .md5 资产拉不动（限流 / 瞬断），但接口已经给了 SHA256：
            // SHA256 已足以完成校验，不因次要校验文件拉取失败而中止更新。
            // ⚠️ OperationCanceledException 不会被这条过滤器吃掉，取消仍然正常向上传播。
            expectedMd5 = "";
        }
        if (expectedMd5.Length == 0 && expectedSha.Length == 0)
        {
            var noChecksum = new MissingChecksumException(
                $"发布「{package.Name}」没有提供任何校验值（没有 .md5 资产，接口也没给 SHA256），已拒绝安装。");
            AppLog.Fail("update", noChecksum, "更新中止｜原因=发布方与待装标记均未提供校验值");
            throw noChecksum;
        }

        // 同一个安装包同时只允许一个下载：前台「立即更新」和后台自动下载会并着走到这里，
        // 原来两条路径共用一个固定 .part 名，会互相截断、覆盖（见报告 MEDIUM-11）。
        var gate = DownloadGates.GetOrAdd(
            Path.GetFullPath(destinationFile), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // ── 链路日志：更新是"最不能出错"的一条链路，失败时必须留有日志线索。 ──
            var sw = System.Diagnostics.Stopwatch.StartNew();
            AppLog.Begin("update", $"下载安装包｜文件={package.Name}｜链接={package.Url}");

            // 按用户设置（自建加速 / 自动 / GitHub 源）把原始链接翻译成候选，逐个尝试：
            // 自建加速经本站 Worker 代签取限时直链，失败自动回落官方直链。
            var candidates = await GithubRoute.ResolveAsync(package.Url.AbsoluteUri, ct).ConfigureAwait(false);
            // 本地反代开着：反代入口排最前（它自己排线路链），它不行再按原候选直连
            candidates = LocalProxyRoute.Prepend(package.Url.AbsoluteUri, candidates);

            // ⚠️ 最近发过坏包（校验不过）的线路排到最后：
            //    明知道那条线路会发坏包还先试它纯属白费流量；
            //    但也不能直接剔除 —— 线路可能已经修好，兜底顺序里仍保留。
            var pending = new List<DownloadCandidate>();
            var demoted = new List<DownloadCandidate>();
            foreach (var c in candidates)
                (IsRecentlyBad(c.Url) ? demoted : pending).Add(c);
            pending.AddRange(demoted);
            candidates = pending;
            if (demoted.Count > 0)
                AppLog.Step("update", $"线路降权｜原因=近期校验失败｜置于末位={string.Join("、", demoted.Select(c => HostOf(c.Url)))}");

            AppLog.Step("update", $"线路候选｜数量={candidates.Count}｜落盘={destinationFile}");
            Exception? lastError = null;
            ChecksumMismatchException? lastMismatch = null;

            for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
            {
                var candidate = candidates[candidateIndex];
                // 临时名带 GUID：就算有地方绕过了上面的 gate，也不会写到同一个 .part 上
                var temp = destinationFile + "." + Guid.NewGuid().ToString("N") + ".part";
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);

                    // 更新包走单连接顺序下载（见 FetchPackageAsync），边下边算增量哈希：
                    // 每个候选带自己的请求头（Referer / X-Api-Key），落盘一次即对整文件校验。
                    // ⚠️ 不走软件下载的分片并行通道 —— 分片按偏移乱序写入，无法增量计算哈希。
                    using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await FetchPackageAsync(candidate, package, temp, md5, sha, progress, ct);

                    var actualMd5 = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
                    var actualSha = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();

                    // 到这里 expected 至少有一项非空（上面已拦），下面两个分支必然有一个置 true
                    var verified = false;
                    var note = "";

                    // 校验不过就把现场记全（期望值 / 实际值 / 哪个算法）—— 这类问题必须能事后复盘，
                    // 只往界面弹一句"校验失败"是查不出所以然的。
                    ChecksumMismatchException Mismatch(string kind, string expected, string actual)
                    {
                        var bad = new ChecksumMismatchException(kind, expected, actual);
                        TryDelete(temp);
                        AppLog.Fail("update", bad, $"更新包校验失败｜文件={package.Name}｜算法={kind}");
                        return bad;
                    }

                    if (expectedMd5.Length > 0)
                    {
                        if (!string.Equals(expectedMd5, actualMd5, StringComparison.OrdinalIgnoreCase))
                            throw Mismatch("MD5", expectedMd5, actualMd5);
                        verified = true;
                        note = "MD5 已校验通过";
                        // 如提供了 SHA256，一并比对
                        if (expectedSha.Length > 0 && !string.Equals(expectedSha, actualSha, StringComparison.OrdinalIgnoreCase))
                            throw Mismatch("SHA256", expectedSha, actualSha);
                    }
                    else
                    {
                        if (!string.Equals(expectedSha, actualSha, StringComparison.OrdinalIgnoreCase))
                            throw Mismatch("SHA256", expectedSha, actualSha);
                        verified = true;
                        note = "SHA256 已校验通过（该发布未提供 MD5）";
                    }

                    // ⚠️ 不能先删旧包再挪：中间失败就新旧都没了。File.Move(overwrite) 原子替换。
                    File.Move(temp, destinationFile, overwrite: true);

                    long finalSize = 0;
                    try { finalSize = new FileInfo(destinationFile).Length; } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("UpdateService", "Shared/Updating/UpdateService.cs:299", __ex); }
                    AppLog.Done("update",
                        $"更新包就绪｜文件={package.Name}｜体积={AppLog.Size(finalSize)}｜校验={note}", sw.Elapsed);

                    return new DownloadedPackage(destinationFile, actualMd5, actualSha, verified, note);
                }
                catch (OperationCanceledException)
                {
                    // 用户取消：清掉残片直接向上传播，不重试其它候选
                    TryDelete(temp);
                    throw;
                }
                catch (Exception ex)
                {
                    // 候选失败（传输中断 / 校验不过 / 磁盘满）：删除 .part，尝试下一条候选。
                    // ⚠️ 当场清理残片：虽然 InstallerCleanup 启动时也会扫掉 *.part，
                    //    但同一次运行里连续失败多条候选会一直占着 %LOCALAPPDATA% 所在分区。
                    TryDelete(temp);
                    lastError = ex;

                    // ⚠️ 校验不过 = **这条线路给的包是坏的**，不是"更新失败" ⇒ 换下一条重下，
                    //    并把这条线路记成"最近发过坏包"。
                    //    否则候选列表末尾明明还挂着可用直连，一次坏包就会让整条更新链路死掉。
                    if (ex is ChecksumMismatchException mismatch)
                    {
                        lastMismatch = mismatch;
                        MarkRecentlyBad(candidate.Url);
                        if (candidateIndex < candidates.Count - 1)
                        {
                            progress?.Report(new DownloadProgress(0, package.Size, 0));
                            AppLog.Warn("update",
                                $"更新包候选校验失败｜候选={candidateIndex + 1}/{candidates.Count}"
                                + $"｜主机={HostOf(candidate.Url)}｜原因={mismatch.Message}｜处置=换下一条重下");
                        }
                        continue;
                    }

                    if (candidateIndex < candidates.Count - 1)
                        AppLog.Warn("update",
                            $"更新包候选不可用｜候选={candidateIndex + 1}/{candidates.Count}"
                            + $"｜主机={HostOf(candidate.Url)}｜原因={ex.GetType().Name}: {ex.Message}｜处置=换下一条");
                }
            }

            // 候选全部试完：能留下校验现场就报现场（诊断价值更高），否则报最后那条下载错误
            if (lastMismatch is not null)
            {
                var final = new ChecksumMismatchException(
                    lastMismatch.Kind, lastMismatch.Expected, lastMismatch.Actual,
                    $"{candidates.Count} 条下载线路给的包都不可信；可在「设置 → 更新」把下载路径换成 GitHub 源后重试");
                AppLog.Fail("update", final,
                    $"更新包校验失败｜文件={package.Name}｜算法={final.Kind}"
                    + $"｜候选={candidates.Count}/{candidates.Count} 全部失败");
                throw final;
            }

            // 所有候选都失败：抛出最后一条错误（没有候选时兜一个通用错误）
            var exhausted = lastError ?? new InvalidOperationException("下载失败。");
            AppLog.Fail("update", exhausted,
                $"更新包下载失败｜文件={package.Name}｜候选={candidates.Count}/{candidates.Count} 全部失败");
            throw exhausted;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 下载目标必须待在 <c>updates</c> 目录里。<see cref="Path.Combine"/> 遇到根路径会**静默丢掉**基目录，
    /// 所以哪怕 <c>package.Name</c> 已经在上游校验过（见 GitHubReleaseSource.IsSafeAssetName），
    /// 写盘前也再断言一次 —— 这个文件随后会被 <see cref="RunInstaller"/> 执行。
    /// </summary>
    private static void EnsureInsideUpdatesDir(string destinationFile)
    {
        if (!IsInsideUpdatesDir(destinationFile))
            throw new InvalidOperationException($"下载目标越出了 updates 目录，已拒绝写入：{destinationFile}");
    }

    /// <summary>路径是否落在 <c>updates</c> 目录内（安装前复核用，不抛异常）。</summary>
    public static bool IsInsideUpdatesDir(string path)
    {
        try { return Path.GetFullPath(path).StartsWith(Path.GetFullPath(UpdatesDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    internal static bool IsUsableInstaller(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !IsInsideUpdatesDir(path) || !File.Exists(path)) return false;
            var file = new FileInfo(path);
            return (file.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || file.Extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
                && string.Equals(file.DirectoryName, Path.GetFullPath(UpdatesDir), StringComparison.OrdinalIgnoreCase)
                && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>per-destination 下载互斥（键 = 目标安装包的绝对路径）。</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DownloadGates = new();

    /// <summary>
    /// 把 package.Md5 里的 "asset:URL" 解析成真正的 32 位十六进制 MD5。
    /// 返回 "" = **这个发布确实没给校验值**；取不到校验文件（网络/限流/取消）一律抛异常。
    /// </summary>
    public static async Task<string> ResolveMd5Async(UpdatePackage package, CancellationToken ct)
    {
        var raw = package.Md5 ?? "";
        if (raw.Length == 0) return "";
        if (!raw.StartsWith("asset:", StringComparison.OrdinalIgnoreCase))
            return NormalizeMd5(raw);

        var url = LocalProxyRoute.Apply(raw[6..]);

        // ⚠️ 此处不允许吞异常：HttpClient 无总超时，请求仅受调用方 ct 约束，
        //    任何异常（含超时与取消）都必须向上传播；
        //    若在此返回 ""，将被判定为"未提供校验值"，导致未校验的安装包被执行。
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        using var resp = await Http.SendAsync(req, ct);

        // 校验文件拿不到 ≠ "没有校验值"，这是必须中止更新的网络故障
        if (!resp.IsSuccessStatusCode)
            throw new MissingChecksumException(
                $"校验文件下载失败（HTTP {(int)resp.StatusCode}），无法校验「{package.Name}」，已中止本次更新。");

        var text = await resp.Content.ReadAsStringAsync(ct);

        // 校验文件里可能是 "d41d8... *ClassSoftwareHub-Setup-dv1.0.0.exe" 这种格式
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (!string.IsNullOrEmpty(package.Name) && trimmed.Contains(package.Name, StringComparison.OrdinalIgnoreCase))
            {
                var hit = NormalizeMd5(trimmed);
                if (hit.Length > 0) return hit;
            }
        }

        // 无一行匹配安装包文件名时，仅当整个文件只含一段 32 位十六进制
        // （单条目 .md5 sidecar）才可使用；多条目 checksum 文件中的哈希
        // 可能属于其他包，误用将导致校验永远无法通过。
        var matches = Regex.Matches(text, @"\b[0-9a-fA-F]{32}\b");
        if (matches.Count == 1) return matches[0].Value.ToLowerInvariant();

        // 多条目且无一匹配本安装包 → 返回空，由上层拒绝安装，不做猜测
        return "";
    }

    private static string NormalizeMd5(string text)
    {
        var m = Regex.Match(text, @"\b[0-9a-fA-F]{32}\b");
        return m.Success ? m.Value.ToLowerInvariant() : "";
    }

    /// <summary>
    /// 给「本地已有安装包，复用前校验」用的：整文件流式算 MD5（+可选 SHA256）。
    /// 与下载路径同一套算法，保证校验口径一致。
    /// </summary>
    public static async Task<(string Md5, string Sha256)> HashFileAsync(string path, bool withSha256, CancellationToken ct)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        using var sha = withSha256 ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;

        await using var fs = File.OpenRead(path);
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = await fs.ReadAsync(buffer, ct)) > 0)
        {
            md5.AppendData(buffer, 0, read);
            sha?.AppendData(buffer, 0, read);
        }

        return (Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant(),
                sha is null ? "" : Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant());
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("UpdateService", "Shared/Updating/UpdateService.cs:474", __ex); }
    }

    // ── "这条线路最近发过坏包"的记账（进程内，不落盘）──
    //
    // 为什么要有：坏包是**节点侧**的问题（自建节点的 spool 把大包写坏，
    // 字节数一样、内容块顺序错乱），同一条线路重下第二遍几乎必然还是坏包 ——
    // 一个包 60+ MB，白下一遍纯属浪费流量和时间。
    // 所以校验不过的那条线路，本次进程内**排到候选队尾**（不是删掉：别的都挂了它还能兜底）。
    //
    // ⚠️ 只按**主机名**记，不按完整 URL：坏的是那台机器，不是那一个文件。
    // ⚠️ 不落盘 + 有 TTL（重启或半小时后自动忘掉）：节点修好了不该被永久拉黑。

    private static readonly ConcurrentDictionary<string, DateTime> _badRouteUntil =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan BadRouteTtl = TimeSpan.FromMinutes(30);

    /// <summary>日志里说"哪条线路"时用主机名 —— 完整 URL 太长，还带着签名参数。</summary>
    private static string HostOf(string url)
    {
        try { return new Uri(url).Host; }
        catch { return url.Length > 48 ? url[..48] + "…" : url; }
    }

    private static bool IsRecentlyBad(string url) =>
        _badRouteUntil.TryGetValue(HostOf(url), out var until) && DateTime.Now < until;

    private static void MarkRecentlyBad(string url) =>
        _badRouteUntil[HostOf(url)] = DateTime.Now.Add(BadRouteTtl);

    // ── 装 ────────────────────────────────────────────────────

    /// <summary>
    /// 静默执行安装包（Inno Setup 参数；.msi 走 msiexec）。
    /// Inno 按同一 AppId 识别已安装版本并原地升级，保留用户已选安装目录。
    ///
    /// ⚠️ 对 .exe（Inno）必须延迟启动，不能直接启动：
    ///    Inno 启动即检查 .iss 的 <c>AppMutex</c>（即本应用的单实例 Mutex），
    ///    检测到应用仍在运行时，提示框会被 /SUPPRESSMSGBOXES 自动按「取消」处理，
    ///    安装静默失败且无任何提示。
    ///    因此借 cmd 的 ping 延迟约 3 秒，为调用方退出应用留出窗口；
    ///    调用方随后应立即退出（见 UpdateFlow.RunAsync / InstallPendingNowAsync）。
    ///
    /// ⚠️ 安装结束后退出码写入 <see cref="InstallOutcomePath"/>：
    ///    安装失败时应用即将退出，若无记录，用户将无感知地停留在旧版本；
    ///    下次启动由 <see cref="ConsumeInstallOutcome"/> 读取并提示。
    ///    .msi 同样经由本路径，保证延迟启动与退出码记录行为一致。
    ///
    /// 不支持的扩展名抛 <see cref="NotSupportedException"/>：
    ///    直接 Process.Start 非 PE 文件时调用本身不抛异常，
    ///    应用会照常退出且未安装任何内容。
    ///
    /// <para>
    /// <paramref name="quiet"/> = true 时把 <c>/SILENT</c> 换成 <c>/VERYSILENT</c>：
    ///   前者还留一条安装进度条，后者整块窗口都不出现。给「下载完自动安装」用 ——
    ///   那条路用户没点任何按钮，凭空冒出一个进度条反而像出了事。
    /// </para>
    /// </summary>
    public static void RunInstaller(string installerPath, bool quiet = false)
    {
        if (string.IsNullOrWhiteSpace(installerPath))
            throw new ArgumentException("安装包路径为空。", nameof(installerPath));

        if (!IsUsableInstaller(installerPath)) throw new IOException("安装包不在更新目录中或不可用。");
        var ext = Path.GetExtension(installerPath).ToLowerInvariant();

        // 记下"要装哪个包、包在不在" —— 应用**紧接着就会退出**，日志到此为止，
        // 安装程序自己的行为不归我们管。所以这行是"点了更新之后什么都没发生"的唯一线索。
        var sizeText = "";
        try
        {
            sizeText = File.Exists(installerPath)
                ? $"（{AppLog.Size(new FileInfo(installerPath).Length)}）"
                : "（⚠ 文件不存在，安装必然失败）";
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("UpdateService", "Shared/Updating/UpdateService.cs:548", __ex); }
        AppLog.Info("update", $"拉起安装程序｜程序={installerPath}{sizeText}");

        // Inno Setup 静默参数：/SP- 不显示"准备安装"提示，/CLOSEAPPLICATIONS 自动关掉占用的应用。
        // ⚠️ 桌面快捷方式（desktopicon 任务）**不再强制勾选**：升级时尊重用户当前的选择 ——
        //    桌面上还留着旧图标就保留它；用户之前删过就显式取消勾选，不再重建。
        //    （手动重跑安装包走交互式「附加任务」页时，.iss 的 InitializeWizard 会按同一逻辑预填。）
        // ⛔⛔ 两种情况都必须**显式表态**，不能「不存在就不传参数」：
        //    静默安装不带任务参数时用的是**默认勾选集**，而 desktopicon 在 .iss 里默认是勾上的
        //    ⇒ 用户把桌面图标删了，更新一次又被装回来。这里用 /MERGETASKS（合并语义）：
        //    将来 .iss 加新任务时不会被顶掉；`!` 前缀表示取消勾选。
        var desktopLnk = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "ClassSoftwareHub.lnk");
        var tasksArg = File.Exists(desktopLnk)
            ? " /MERGETASKS=\"desktopicon\""
            : " /MERGETASKS=\"!desktopicon\"";
        var innoArgs =
            (quiet ? "/SP- /VERYSILENT" : "/SP- /SILENT")
            + " /NORESTART /CLOSEAPPLICATIONS /SUPPRESSMSGBOXES" + tasksArg;

        if (ext == ".msi")
        {
            // ⚠️ /norestart 在「安装成功、等待重启」时返回 3010 / 1641，二者是成功语义，
            //    由 ConsumeInstallOutcome 归一化，避免上层按「非 0 = 失败」误报并诱导反复重装。
            LaunchThroughCmd(installerPath, $"msiexec /i \"{installerPath}\" /qb /norestart");
            return;
        }

        if (ext != ".exe")
            throw new NotSupportedException($"不支持的安装包类型「{ext}」，已取消安装。");

        LaunchThroughCmd(installerPath, $"\"{installerPath}\" {innoArgs}");
    }

    /// <summary>
    /// 经 cmd 启动安装器：先延迟约 3 秒供应用退出，安装结束后将退出码写入结果文件。
    ///
    /// ⚠️ 必须以 <c>/V:ON</c> 启用延迟变量扩展，才能在安装器退出后取到其退出码
    ///    （<c>%errorlevel%</c> 在整行解析时即被展开，取到的是 ping 的退出码，无意义）。
    ///    经环境变量延迟展开路径及参数，保留路径和任务参数中的感叹号。
    /// </summary>
    private static void LaunchThroughCmd(string installerPath, string commandLine)
    {
        // ⚠️ 延迟用 ping 而非 timeout：timeout 在无控制台（CreateNoWindow=true）时
        //    报"输入重定向不受支持"并立即退出，起不到等待作用。
        //    ping -n 4 即 3 次间隔，约 3 秒。
        const string delay = "ping -n 4 127.0.0.1 >nul";

        Directory.CreateDirectory(UpdatesDir);
        var outcome = InstallOutcomePath;
        try { File.Delete(outcome); } catch { /* 上一次的残留，盖不掉也无妨 */ }

        // 延迟展开结果不会再次解析其中的 ! 或 %。仅把固定命令写入命令行。
        var arguments = $"/D /V:ON /c {delay} & !CSH_COMMAND! & echo !CSH_ID! !errorlevel! >\"!CSH_RESULT!\"";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            psi.Environment["CSH_COMMAND"] = commandLine;
            psi.Environment["CSH_ID"] = RollbackCache.ActiveAttemptId ?? "";
            psi.Environment["CSH_RESULT"] = outcome;
            psi.Environment.Remove("ERRORLEVEL");
            // 仅启动 cmd 进程即返回（调用方随后必须立即退出应用）；
            // 退出码由 cmd 在安装器结束后写入文件，本进程不等待。
            Process.Start(psi)?.Dispose();
            AppLog.Info("update", "安装程序已排队｜延时=约 3 秒｜目的=等待应用退出并释放文件占用");
        }
        catch (Exception ex)
        {
            RollbackCache.ClearAttempt();
            throw new InvalidOperationException($"启动安装程序失败：{ex.Message}", ex);
        }
    }

    /// <summary>上一次静默安装的退出码落在这儿（由 <see cref="LaunchThroughCmd"/> 写）。在 updates 目录里。</summary>
    public static string InstallOutcomePath => Path.Combine(UpdatesDir, "install-outcome.txt");

    /// <summary>最近一次安装结果是否为「成功但需重启」（MSI 退出码 3010 / 1641）。供上层读取以提示重启。</summary>
    public static bool RebootRequired { get; private set; }

    /// <summary>
    /// 读走并删掉上一次安装的退出码记录。
    /// <c>null</c> = 没有记录（老版本装的 / 文件还没写完 / 已经被读过 / 内容不可解析）；
    /// <c>0</c> = 安装器报成功；<b>非 0 = 装失败了</b>，而当时应用已经退出，需要补一句提示。
    /// ⚠️ 3010 / 1641 是「安装成功、等待重启」，按 0 处理并置 <see cref="RebootRequired"/>，
    ///    否则上层按「非 0 = 失败」会误报「上次更新可能没有成功」并诱导用户反复重装。
    /// </summary>
    public static int? ConsumeInstallOutcome(out bool retryFull)
    {
        retryFull = false;
        // 先读走"这次本来要装哪个版本、拉的是哪种包"（由 UpdateFlow 在拉起安装器前写入）。
        var attemptVersion = RollbackCache.ReadAttemptVersion();
        var attemptSlim = RollbackCache.ReadAttemptSlim();

        try
        {
            var path = InstallOutcomePath;
            var id = RollbackCache.ReadAttemptId();
            if (!File.Exists(path) || !RollbackCache.MatchesOutcome(File.ReadAllText(path).Trim(), id, out var code))
            {
                // 安装器可能还没退出。仅让超时的尝试过期，不据此推断安装失败。
                if (File.Exists(RollbackCache.AttemptPath) &&
                    RollbackCache.ShouldExpire(DateTime.UtcNow, File.GetLastWriteTimeUtc(RollbackCache.AttemptPath)))
                    RollbackCache.ClearAttempt();
                return null;
            }
            File.Delete(path);
            RollbackCache.ClearAttempt();
            if (code == 1602) return null; // MSI 用户取消

            if (code is 0 or 3010 or 1641)
            {
                RebootRequired = code != 0;
                // 启动壳可能已因瘦包缺组件发起回滚，不能用安装器的成功码抹掉它。
                if (!attemptSlim && !string.IsNullOrEmpty(attemptVersion) &&
                    VersionCompare.Compare(RollbackCache.ReadPreferFullVersion(), attemptVersion) == 0)
                    RollbackCache.ClearPreferFull();
                return 0;
            }
            if (!string.IsNullOrEmpty(attemptVersion) && attemptSlim)
            {
                // 瘦包安装失败（运行库复查不过 / 迁移被拒等）：不阻止整个版本，
                // 只记「该版本改用完整包」—— 下次检查用完整包重试一次（2027-01-01）。
                RollbackCache.WritePreferFull(attemptVersion, $"上次瘦包安装未成功（退出码 {code}）");
                retryFull = VersionCompare.Compare(RollbackCache.ReadPreferFullVersion(), attemptVersion) == 0;
                AppLog.Warn("update",
                    $"上次瘦包安装未成功｜退出码={code}｜已标记该版本改用完整包={attemptVersion}");
            }

            // 非 0 且拉的是完整包（或旧版本没记包类型）= 这次静默安装真的失败了（应用当时已经退出）。
            // 记下失败版本，更新检查会跳过它 —— 否则旧版启动后自动下载（复用本地坏包）并再次安装，
            // 形成「失败 → 回滚 → 再装」死循环。
            if (code != 0 && !string.IsNullOrEmpty(attemptVersion) && !attemptSlim)
            {
                if (VersionCompare.Compare(RollbackCache.ReadPreferFullVersion(), attemptVersion) == 0)
                    RollbackCache.ClearPreferFull();
                RollbackCache.WriteBlockMarker(attemptVersion, $"上次静默安装失败（退出码 {code}）");
                AppLog.Warn("update", $"上次安装未成功｜退出码={code}｜已记录跳过版本={attemptVersion}");
            }

            RebootRequired = false;
            return code;
        }
        catch
        {
            // 读取失败视为无记录：宁可漏报，不可误报
            return null;
        }
    }

    /// <summary>更新包的落地目录：%LOCALAPPDATA%\ClassSoftwareHub\updates</summary>
    public static string UpdatesDir => Path.Combine(AppPaths.DataDir, "updates");


    /// <summary>更新包边下边算哈希（每个候选带自己的请求头）。</summary>
    private static async Task FetchPackageAsync(
            DownloadCandidate candidate, UpdatePackage package, string temp,
            IncrementalHash md5, IncrementalHash sha, IProgress<DownloadProgress>? progress, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, candidate.Url);
            candidate.ApplyTo(req);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? package.Size;
    
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            // File.Create 是截断式的 —— 换下一条候选时天然从头写，不会把两段拼在一起
            await using var dst = File.Create(temp);
    
            var buffer = new byte[128 * 1024];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long done = 0;
            long lastTick = -200;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                md5.AppendData(buffer, 0, read);
                sha.AppendData(buffer, 0, read);
                done += read;
    
                if (total > 0 && clock.ElapsedMilliseconds - lastTick >= 120)
                {
                    lastTick = clock.ElapsedMilliseconds;
                    progress?.Report(new DownloadProgress(done, total, SpeedOf(done, clock)));
                }
            }
    
            // 少一截就别往下走了：说了多少就得拿到多少。
            // 在这里拦住，报的是"下载不完整"（比后面那句"校验不通过"好懂），也不会把半截包当成"这条线路给的包"。
            if (total > 0 && done != total)
                throw new IOException($"下载不完整：拿到 {done} 字节，应为 {total} 字节");
    
            if (total > 0) progress?.Report(new DownloadProgress(done, total, SpeedOf(done, clock)));
        }

    private static double SpeedOf(long done, System.Diagnostics.Stopwatch clock)
        {
            var seconds = clock.Elapsed.TotalSeconds;
            return seconds >= 0.15 ? done / seconds : 0;
        }

}

/// <summary>按 SemVer 比版本字符串。</summary>
public sealed class VersionTextComparer : IComparer<string>
{
    public int Compare(string? x, string? y) => VersionCompare.Compare(x, y);
}
