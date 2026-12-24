using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Shared.Platform;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 关于页「链接测速」的一条检测目标：分组、功能名称与用途说明；实际探测地址由本类维护。
/// </summary>
public sealed record NetCheckTarget(string Group, string Name, string? Description = null);

/// <summary>检测结论：正常 / 可用但过慢 / 不可用。</summary>
public enum NetCheckOutcome
{
    Good,
    Slow,
    Failed,
}

/// <summary>一条检测结果。<paramref name="Text"/> 是可直接显示的书面语文案。</summary>
public sealed record NetCheckResult(string Group, string Name, NetCheckOutcome Outcome, string Text);

/// <summary>
/// 关于页「链接测速」的探测服务（2026-12-22）。
///
/// <para>
/// 按「用户实际用到的功能」列出，不再用「主入口 / 备用入口」这类只有维护者看得懂的说法：
/// <list type="bullet">
///   <item><b>下载线路</b>：对同一个固定文件发 <c>Range</c> 请求（最多 256 KB，1.5 秒窗口），
///   按平均速度给结论。复用了 <see cref="GithubMirror"/> 的镜像表与 <see cref="MirrorSign"/>
///   的自建节点签名，不另建名单。</item>
///   <item><b>在线功能</b>：软件数据同步、首页公告、回声洞、法律条款、电教指南库各自读取真实文件；
///   软件投稿、反馈、上传、下载、喊话、激活等功能共用同一个自建后端，只对健康检查地址测一次延迟，
///   结果同时填到这些功能行（不重复打请求）。</item>
/// </list>
/// </para>
///
/// <para>
/// ⛔ 只发只读 GET（下载线路带 Range），不碰任何写接口的 POST。
/// ⛔ 不探测 GitHub API 的 releases 接口：匿名配额只有 60 次/小时，反复测会把更新检查打挂。
/// </para>
/// </summary>
public static class NetDiagnostics
{
    /// <summary>测速最多读取的字节数（Range 上界，别为了测速把整个包拖下来）。</summary>
    public const long MaxProbeBytes = 256 * 1024;

    /// <summary>读到的量低于此值视为「过慢 / 基本不能用」。</summary>
    public const long MinUsableBytes = 64 * 1024;

    private const int MaxConcurrency = 5;

    private const string ProbeBranch = "main";

    /// <summary>固定测速文件：桌面仓库里的版本配图（约 1.1 MB，位置与内容稳定）。</summary>
    private static readonly string ProbeFilePath = "Assets/dv1.2.png";

    private static readonly string ProbeRawUrl =
        $"https://raw.githubusercontent.com/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}/{ProbeBranch}/{ProbeFilePath}";

    private const string DownloadGroup = "下载线路 · 按速度";
    private const string OnlineGroup = "在线功能 · 按延迟";

    private static readonly TimeSpan ReadWindow = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan LatencyTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan SignTimeout = TimeSpan.FromSeconds(5);

    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.None,
        SslProtocols = HttpTls.Protocols,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private static readonly Lazy<ProbeSpec[]> Specs = new(BuildSpecs);

    /// <summary>界面按这个顺序铺占位行，结果回来后就地填写。</summary>
    public static IReadOnlyList<NetCheckTarget> Targets { get; } =
        Specs.Value.Select(s => s.Target).ToArray();

    /// <summary>
    /// 并发跑完全部检测；每出一条就回调一次（可能来自线程池线程，调用方自己切回 UI 线程）。
    /// 同一个探测地址只打一次请求（例如多个在线功能共用的自建后端），结果分发给对应各行。
    /// </summary>
    public static async Task RunAsync(Action<NetCheckResult>? onResult, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(MaxConcurrency);
        var shared = new ConcurrentDictionary<string, Lazy<Task<ProbeOutcome>>>(StringComparer.Ordinal);

        var tasks = new List<Task>(Specs.Value.Length);
        foreach (var spec in Specs.Value)
        {
            var captured = spec;
            tasks.Add(Task.Run(async () =>
            {
                var key = captured.Kind + "|" + (captured.Url ?? captured.Target.Name);
                var lazy = shared.GetOrAdd(key, _ => new Lazy<Task<ProbeOutcome>>(
                    () => RunLimitedAsync(captured, gate, ct),
                    LazyThreadSafetyMode.ExecutionAndPublication));

                ProbeOutcome outcome;
                try
                {
                    outcome = await lazy.Value.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("net-test", $"检测异常｜功能={captured.Target.Name}｜{ex.GetType().Name}: {ex.Message}");
                    outcome = new ProbeOutcome(NetCheckOutcome.Failed, "检测失败");
                }

                if (!ct.IsCancellationRequested)
                    onResult?.Invoke(new NetCheckResult(captured.Target.Group, captured.Target.Name,
                        outcome.Outcome, outcome.Text));
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task<ProbeOutcome> RunLimitedAsync(ProbeSpec spec, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ProbeAsync(spec, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static ProbeSpec[] BuildSpecs()
    {
        var specs = new List<ProbeSpec>
        {
            ProbeSpec.Download(DownloadGroup, "GitHub 官方下载线路（raw.githubusercontent.com）",
                "直接从 GitHub 读取文件，不做加速", ProbeRawUrl),
            ProbeSpec.Accelerator(DownloadGroup, "自建加速下载线路（download.classsoftwarehub.cn）",
                "签名加速通道，设置里的「自建加速服务」"),
        };

        foreach (var channel in GithubMirror.Channels)
            specs.Add(ProbeSpec.Download(DownloadGroup, $"{channel.Name} 公益镜像",
                "第三方公益加速通道", GithubMirror.MirrorUrl(ProbeRawUrl, channel)));

        specs.Add(ProbeSpec.Download(DownloadGroup, "jsDelivr CDN（cdn.jsdelivr.net）",
            "公共 CDN，用于图标与内容读取",
            $"https://cdn.jsdelivr.net/gh/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}@{ProbeBranch}/{ProbeFilePath}"));
        specs.Add(ProbeSpec.Download(DownloadGroup, "Fastly CDN（fastly.jsdelivr.net）",
            "公共 CDN，jsDelivr 的备用节点",
            $"https://fastly.jsdelivr.net/gh/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}@{ProbeBranch}/{ProbeFilePath}"));

        // ── 在线功能：能直接读真实文件的按文件测 ───────────────────────────
        specs.Add(ProbeSpec.Latency(OnlineGroup, "软件数据同步",
            "软件清单、分类与应用数据 · raw.githubusercontent.com",
            $"https://raw.githubusercontent.com/{ShellConfig.SiteRepoOwner}/{ShellConfig.SiteRepoName}/{ShellConfig.SiteRepoBranch}/软件数据/categories.json"));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "首页公告",
            "应用内公告内容 · raw.githubusercontent.com",
            $"https://raw.githubusercontent.com/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}/{ProbeBranch}/公告/all.json"));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "回声洞",
            "回声洞字条内容 · raw.githubusercontent.com",
            $"https://raw.githubusercontent.com/{ShellConfig.SiteRepoOwner}/{ShellConfig.SiteRepoName}/{ShellConfig.SiteRepoBranch}/回声洞/messages/message1.json"));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "法律条款",
            "用户协议、隐私政策与免责声明 · classsoftwarehub.us.ci",
            ShellConfig.SiteUrl.TrimEnd('/') + "/legal.json"));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "电教指南库",
            "文档库外部指南文章来源 · www.cnel.top",
            "https://www.cnel.top/"));

        // ── 在线功能：共用自建后端的功能逐项列出，共用一次健康检查测量 ──────
        const string backend = "https://api.classsoftwarehub.cn/api/ping";
        specs.Add(ProbeSpec.Latency(OnlineGroup, "软件投稿", "提交软件到软件库 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "回声洞投稿", "向回声洞提交字条 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "反馈提交", "提交问题与建议 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "文件上传", "上传安装包、图标与预览图 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "私有文件下载", "下载投稿文件 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "教室喊话", "收发教室喊话 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "授权激活", "用激活码开通在线服务 · api.classsoftwarehub.cn", backend));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "在线心跳", "应用在线状态统计 · api.classsoftwarehub.cn", backend));

        // 自建后端的两个备用地址（主地址不通时功能会自动切换过去）
        specs.Add(ProbeSpec.Latency(OnlineGroup, "在线功能备用线路（submit.132614.xyz）",
            "主线路不通时自动切换", "https://submit.132614.xyz/api/ping"));
        specs.Add(ProbeSpec.Latency(OnlineGroup, "在线功能备用线路（cshapi.132614.xyz）",
            "主线路不通时自动切换", "https://cshapi.132614.xyz/api/ping"));

        return specs.ToArray();
    }

    private static async Task<ProbeOutcome> ProbeAsync(ProbeSpec spec, CancellationToken ct)
    {
        return spec.Kind switch
        {
            ProbeKind.Download => await ProbeDownloadAsync(spec.Target, spec.Url!, null, ct).ConfigureAwait(false),
            ProbeKind.Latency => await ProbeLatencyAsync(spec.Target, spec.Url!, ct).ConfigureAwait(false),
            _ => await ProbeAcceleratorAsync(spec.Target, ct).ConfigureAwait(false),
        };
    }

    private static async Task<ProbeOutcome> ProbeAcceleratorAsync(NetCheckTarget target, CancellationToken ct)
    {
        // 自建节点只认限时签名链接，且抓签名链接必须带 Referer / 可能的 X-Api-Key。
        // 直接复用 MirrorSign.Candidate，免得和真实下载链路漏带同一个头。
        string? signed;
        using (var signCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            signCts.CancelAfter(SignTimeout);
            try
            {
                signed = await MirrorSign.GetSignedUrlAsync(ProbeRawUrl, signCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Failed("签名超时");
            }
            catch (Exception ex)
            {
                AppLog.Warn("net-test", $"自建加速签名异常｜{ex.GetType().Name}: {ex.Message}");
                return Failed("无法获取签名");
            }
        }

        if (string.IsNullOrEmpty(signed))
            return Failed("无法获取签名");

        var candidate = MirrorSign.Candidate(signed);
        return await ProbeDownloadAsync(target, candidate.Url, candidate, ct).ConfigureAwait(false);
    }

    private static async Task<ProbeOutcome> ProbeDownloadAsync(
        NetCheckTarget target, string url, DownloadCandidate? candidate, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(DownloadTimeout);
        var token = linked.Token;

        var watch = Stopwatch.StartNew();
        long received = 0;
        double latencyMs = 0;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, MaxProbeBytes - 1);
            request.Headers.UserAgent.ParseAdd($"ClassSoftwareHub/{ShellConfig.ShellVersion} net-test");
            candidate?.ApplyTo(request);

            using var response = await Http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            latencyMs = watch.Elapsed.TotalMilliseconds;

            if (!response.IsSuccessStatusCode)
                return Failed($"服务返回错误（{(int)response.StatusCode}）");

            var readWatch = Stopwatch.StartNew();
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var buffer = new byte[32 * 1024];
            while (received < MaxProbeBytes && readWatch.Elapsed < ReadWindow)
            {
                var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read <= 0) break;
                received += read;
            }

            if (received <= 0)
                return new ProbeOutcome(NetCheckOutcome.Slow, "连接成功但无数据");

            var seconds = Math.Max(readWatch.Elapsed.TotalSeconds, 0.05);
            var speed = received / seconds;

            if (received >= MinUsableBytes)
                return new ProbeOutcome(NetCheckOutcome.Good, $"{FormatSpeed(speed)} · 延迟 {latencyMs:0} ms");

            return new ProbeOutcome(NetCheckOutcome.Slow, $"{FormatSpeed(speed)}（过慢）· 延迟 {latencyMs:0} ms");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (received <= 0)
                return Failed(latencyMs > 0 ? "读取超时" : "连接超时");

            var seconds = Math.Max(watch.Elapsed.TotalSeconds, 0.05);
            var speed = received / seconds;
            return received >= MinUsableBytes
                ? new ProbeOutcome(NetCheckOutcome.Good, $"{FormatSpeed(speed)} · 延迟 {latencyMs:0} ms")
                : new ProbeOutcome(NetCheckOutcome.Slow, $"{FormatSpeed(speed)}（过慢）· 延迟 {latencyMs:0} ms");
        }
        catch (HttpRequestException ex)
        {
            AppLog.Warn("net-test", $"下载线路检测失败｜功能={target.Name}｜{ex.Message}");
            return Failed("无法连接");
        }
        catch (Exception ex)
        {
            AppLog.Warn("net-test", $"下载线路检测失败｜功能={target.Name}｜{ex.GetType().Name}: {ex.Message}");
            return Failed("检测失败");
        }
    }

    private static async Task<ProbeOutcome> ProbeLatencyAsync(
        NetCheckTarget target, string url, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(LatencyTimeout);
        var token = linked.Token;

        var watch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd($"ClassSoftwareHub/{ShellConfig.ShellVersion} net-test");
            using var response = await Http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return Failed($"服务返回错误（{(int)response.StatusCode}）");

            return new ProbeOutcome(NetCheckOutcome.Good,
                $"可用 · 延迟 {watch.Elapsed.TotalMilliseconds:0} ms");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed("连接超时");
        }
        catch (HttpRequestException ex)
        {
            AppLog.Warn("net-test", $"在线功能检测失败｜功能={target.Name}｜{ex.Message}");
            return Failed("无法连接");
        }
        catch (Exception ex)
        {
            AppLog.Warn("net-test", $"在线功能检测失败｜功能={target.Name}｜{ex.GetType().Name}: {ex.Message}");
            return Failed("检测失败");
        }
    }

    private static ProbeOutcome Failed(string text) => new(NetCheckOutcome.Failed, text);

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond >= 1024 * 1024)
            return $"{bytesPerSecond / 1024 / 1024:0.00} MB/s";
        return $"{bytesPerSecond / 1024:0} KB/s";
    }

    private enum ProbeKind { Download, Latency, Accelerator }

    private sealed record ProbeOutcome(NetCheckOutcome Outcome, string Text);

    private sealed record ProbeSpec(NetCheckTarget Target, ProbeKind Kind, string? Url)
    {
        public static ProbeSpec Download(string group, string name, string description, string url)
            => new(new NetCheckTarget(group, name, description), ProbeKind.Download, url);

        public static ProbeSpec Latency(string group, string name, string description, string url)
            => new(new NetCheckTarget(group, name, description), ProbeKind.Latency, url);

        public static ProbeSpec Accelerator(string group, string name, string description)
            => new(new NetCheckTarget(group, name, description), ProbeKind.Accelerator, null);
    }
}
