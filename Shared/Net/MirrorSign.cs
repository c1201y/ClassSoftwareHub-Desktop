using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 自建 GitHub 加速节点（开源实现 gh-stream，线上入口 <see cref="NodeBaseUrl"/>）的「换签名链接」客户端。
///
/// 节点规则（⚠️ 节点本身可达，反倒是站点后端域名走不通，所以是直连节点）：
///   · 只认限时签名链接 <c>GET /d?u=&lt;urlencode(原始链接)&gt;&amp;e=&lt;过期秒&gt;&amp;s=&lt;HMAC 签名&gt;</c>；
///     **不支持前缀拼接** —— <c>节点/&lt;原始链接&gt;</c> 这种写法对任何 Referer 都返回 403；
///   · 节点 <c>REFERER_MODE=strict</c> ⇒ 抓签名链接**必须带 Referer**（见 <see cref="Referer"/>），
///     不带一律 <c>403 Referer 不被允许</c>（白名单 classsoftwarehub.us.ci / 132614.xyz / xfane.com /
///     classsoftwarehub.cn，含子域）；
///   · 签名链 <b>15 分钟</b>过期，过期后返回 <c>410 链接已过期</c>。
///
/// ── 密钥从哪来（⚠️ 本仓库是公开的，所以密钥**绝不写进源码**）────────────────────
/// 换签名要凭服务端的 <c>SIGN_API_KEY</c>，按顺序去三处找（见 <see cref="ResolveApiKey"/>）：
///   ① 环境变量 <see cref="KeyEnvVar"/>；
///   ② exe 同目录的 <see cref="KeyFileName"/> —— **发布版靠它**，打包时注入（这个文件在 .gitignore 里）；
///   ③ 本机数据目录的同名文件 —— 开发机上放一份常驻，重编不会被冲掉。
/// 三处都没有 ⇒ 自建加速整条跳过、安静回退公益镜像：**功能不会坏，只是不走节点**。
///
/// ⛔ 也**不要在客户端本地算 HMAC**。节点 <c>SIGN_BIND=off</c> 时本地算确实也通，但那样
///    得把 <c>URL_SECRET</c> —— 一个能**自定义过期时间**的万能签名密钥 —— 塞进公开分发的安装包里；
///    <c>/sign</c> 只暴露一个「换 15 分钟签名」的钥匙，危害小得多。而且过期时间由服务端时钟说了算，
///    客户端系统时间不准也不会拿到一条出生即过期的链接。
///
/// ⚠️ 说句实话：密钥不写进 git ≠ 密钥保密。发布包里仍然能 dump 出来（客户端要能用，就得拿得到）。
///    真正的止血点是**服务端限流 + 定期轮换这把钥匙**。想彻底不见密钥只有一条路：让站点后端代签。
///
/// 本类只负责「拿到链接」，失败一律返回 null 不抛异常 —— 回退决策留给 <see cref="GithubRoute"/>。
/// </summary>
public static class MirrorSign
{
    /// <summary>日志用的 tag（下载选路相关，全走这一个）。</summary>
    private const string LogTag = "download-route";

    /// <summary>节点线上入口。换域名时只改这里一处。</summary>
    public const string NodeBaseUrl = "https://download.classsoftwarehub.cn";

    /// <summary>
    /// 抓签名链接时必须携带的 Referer（节点 Referer 白名单里的站点域）。
    /// ⚠️ 这是节点放行的**硬要求**，不是可选优化 —— 不带它必被 403。
    /// </summary>
    public const string Referer = "https://classsoftwarehub.cn/";

    /// <summary>节点密钥的文件名。⛔ **这个文件绝不进 git**（.gitignore 里已挡）。</summary>
    public const string KeyFileName = "gh-node-key.txt";

    /// <summary>节点密钥的环境变量名（本地调试 / CI 里临时给，优先级最高）。</summary>
    public const string KeyEnvVar = "CSH_GH_NODE_KEY";

    /// <summary>单次换签请求的超时。这是个几百字节的 JSON 接口，不该按文件的超时算。</summary>
    private const int RequestTimeoutMs = 8000;

    /// <summary>
    /// 单个代签入口的单次上限（自上游 1.6）。刻意比 <see cref="RequestTimeoutMs"/> 短：
    /// sign.* 通常 3 秒多才回，给 5 秒余量；再久就是这条不通了，换下一条比干等划算。
    /// </summary>
    private const int SignEndpointTimeoutMs = 5000;

    /// <summary>整轮失败后多久内不再重试 —— 否则网络不通时每次下载都要白等 8 秒。</summary>
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromMinutes(5);

    // ⚠️ 代签入口含第三方边缘域（sign.*），刻意不挂 ClientAuthHandler：
    //    请求不带激活凭证，也不会在 401 时弹出激活对话框（见 GetSignedUrlAsync 的注释）。
    private static readonly HttpClient Http = new HttpClient(global::ClassSoftwareHub.Shared.Platform.HttpTls.Handler())
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    private static readonly object Gate = new();

    /// <summary>
    /// 签名缓存：<c>原始链接 → (签名链接, 到期时刻)</c>。
    /// ⚠️ 代签接口（cshapi / submit）在国内**时通时不通**，每次下载都重新签就必然频繁失败、
    ///    一失败就掉到公益镜像（几百 KB/s）。签名本身带 15 分钟有效期（URL 里的 <c>e=</c>），
    ///    缓存到过期前复用，能把对接口的依赖降到最低。
    /// </summary>
    private static readonly Dictionary<string, (string Signed, DateTime Expiry)> Cache = new(StringComparer.Ordinal);
    private static DateTime _retryAfter = DateTime.MinValue;

    private static readonly object KeyGate = new();
    private static bool _keyProbed;
    private static string? _apiKey;
    private static string? _keySource;

    /// <summary>
    /// 把一条签名链接包成下载候选 —— <c>Referer</c> 与 <c>X-Api-Key</c> 跟它绑在一起走，
    /// 谁都不会漏带（节点要 Referer、签名若绑了密钥还要 Key，二者都必须随链接发出）。
    /// </summary>
    public static DownloadCandidate Candidate(string signedUrl) =>
        new(signedUrl, Referer, ResolveApiKey());

    /// <summary>
    /// GitHub 文件直链 → 节点签发的限时下载链接。取不到一律返回 null（调用方回退公益镜像），**不抛异常**。
    ///
    /// 失败（含 401 密钥失效 / 400 目标不在范围 / 429 限流 / 503 服务端没配密钥 / 网络不通）
    /// 后 5 分钟内不再重试，省掉每次下载的 8 秒白等。
    /// </summary>
    public static async Task<string?> GetSignedUrlAsync(string githubUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(githubUrl)) return null;

        // 缓存命中且未过期就直接用，完全不碰网络（签名有效期约 15 分钟）
        lock (Gate)
        {
            if (Cache.TryGetValue(githubUrl, out var hit) && hit.Expiry > DateTime.UtcNow.AddMinutes(1))
            {
                Core.AppLog.Info(LogTag, $"自建加速｜步骤=复用缓存签名｜剩余有效期>1 分钟｜主机={NodeBaseUrl}");
                return hit.Signed;
            }
        }

        // ── 第一步：**服务端代签** ─────────────────────────
        // Win7 版用的就是这条：`/api/mirror-sign?url=...`，**不带任何认证头**，
        // 密钥由 Worker 端持有。代签客户端刻意不挂 ClientAuthHandler：既不向 sign.* 等
        // 第三方边缘域发送激活令牌，也不会在 401 时弹出激活对话框（与上方注释一致）。
        // 若只走本地密钥直签（`/sign` + `X-Api-Key`），密钥一旦轮换就全面 401，
        // 只能退到公益镜像（而公益镜像限并发）。
        // 先试代签：不依赖本机任何密钥文件，能通就不会再掉进公益镜像。
        // ⚠️ 代签接口会间歇性抽风（TLS 被重置 / 超时），单次失败不代表不可用 —— 重试 2 轮、间隔 300ms。
        // ⚠️ 每轮必须单独掐表：静态 HttpClient 是 InfiniteTimeSpan，不自己限时的话一次 TLS 卡死
        //    会把整次下载挂到系统级超时（几分钟），用户看到的就是"点了下载没反应"。
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            string? viaServer;
            using (var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                attemptCts.CancelAfter(RequestTimeoutMs);
                try
                {
                    viaServer = await TryServerSignAsync(githubUrl, attemptCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    Core.AppLog.Warn(LogTag, $"自建加速代签超时｜轮次={attempt}｜超时阈值={RequestTimeoutMs}ms");
                    viaServer = null;
                }
            }

            if (viaServer is not null)
            {
                RememberSigned(githubUrl, viaServer);
                return viaServer;
            }

            if (attempt < 2)
            {
                try { await Task.Delay(300, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
            }
        }

        // ── 第二步：本地密钥直签（旧路径，作为后备）──────────
        var apiKey = ResolveApiKey();
        if (apiKey is null) return null;

        lock (Gate)
        {
            if (DateTime.UtcNow < _retryAfter) return null;    // 刚失败过，先别试
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(RequestTimeoutMs);

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                NodeBaseUrl + "/sign?url=" + Uri.EscapeDataString(githubUrl));
            request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);

            using var response = await Http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                Cool();
                Core.AppLog.Info(LogTag,
                    $"自建加速签名失败｜端点=/sign｜HTTP={(int)response.StatusCode}"
                    + $"{StatusHint((int)response.StatusCode)}｜处置=改用公益镜像");
                return null;
            }

            var signed = Parse(await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false));
            if (signed is null)
            {
                Cool();
                Core.AppLog.Info(LogTag, "自建加速签名失败｜端点=/sign｜原因=响应中无可用 url｜处置=改用公益镜像");
                return null;
            }

            Core.AppLog.Info(LogTag, $"自建加速签名成功｜主机={NodeBaseUrl}");
            return signed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;                                              // 用户自己取消的，照实往上抛
        }
        catch (Exception ex)
        {
            Cool();
            Core.AppLog.Info(LogTag,
                $"自建加速不可用｜原因={ex.GetType().Name}: {ex.Message}"
                + $"｜冷却={FailureCooldown.TotalMinutes:0} 分钟｜处置=改用公益镜像");
            return null;
        }
    }

    /// <summary>
    /// 启动时写一行「密钥就位情况」到日志（**只说找了哪儿、绝不打印密钥本身**）。
    /// 排障时一眼看出「这版包到底带没带钥匙」，不用靠一次真下载去试。
    /// </summary>
    public static void LogKeyStatus()
    {
        if (ResolveApiKey() is not null)
        {
            Core.AppLog.Info(LogTag, $"自建加速节点密钥已就绪｜来源={_keySource}");
            return;
        }

        Core.AppLog.Info(LogTag,
            $"自建加速未启用｜原因=未配置节点密钥｜已查找=环境变量 {KeyEnvVar}／exe 同目录／数据目录 {KeyFileName}"
            + "｜处置=GitHub 下载一律改用公益镜像");
    }

    /// <summary>
    /// 找节点密钥。顺序：环境变量 → exe 同目录 → 本机数据目录。**只读文件、绝不联网取**，
    /// 免得变成「拿不到配置就连下载都做不了」。结果缓存，一个进程内只探一次。
    /// </summary>
    private static string? ResolveApiKey()
    {
        lock (KeyGate)
        {
            if (_keyProbed) return _apiKey;
            _keyProbed = true;

            var sources = new (string Name, string? Raw)[]
            {
                ($"环境变量 {KeyEnvVar}", Environment.GetEnvironmentVariable(KeyEnvVar)),
                ("exe 同目录", ReadIfExists(Path.Combine(AppContext.BaseDirectory, KeyFileName))),
                ("本机数据目录", ReadIfExists(Path.Combine(Core.AppPaths.DataDir, KeyFileName))),
            };

            foreach (var (name, raw) in sources)
            {
                var key = raw?.Trim();
                if (!string.IsNullOrEmpty(key))
                {
                    _apiKey = key;
                    _keySource = name;
                    break;
                }
            }

            return _apiKey;
        }
    }

    private static string? ReadIfExists(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch
        {
            return null;                                        // 读不到就当没有，不打断下载
        }
    }

    private static void Cool()
    {
        lock (Gate) _retryAfter = DateTime.UtcNow + FailureCooldown;
    }

    /// <summary>把常见失败码翻译成一句人话，写进日志，方便远程排查到底卡在哪。</summary>
    private static string StatusHint(int code) => code switch
    {
        400 => "（目标链接不在可加速范围）",
        401 or 403 => "（密钥无效或已轮换，检查 gh-node-key.txt）",
        410 => "（签名已过期）",
        429 => "（节点限流）",
        503 => "（节点未配置 SIGN_API_KEY）",
        _ => "",
    };

    /// <summary>
    /// 服务端代签（免密钥）。回包形如 <c>{"success":true,"url":"https://..."}</c>。
    /// </summary>
    private static async Task<string?> TryServerSignAsync(string githubUrl, CancellationToken ct)
    {
        var query = "?url=" + Uri.EscapeDataString(githubUrl);

        var endpoints = new[]
        {
            // ⛔⛔ **必须排第一**：3 秒多即返回可用签名，签出来的链接真能下到文件。
            //    （自上游 1.6 补；Win7 版早就有这条，移植版此前漏了。）
            "https://sign.classsoftwarehub.us.ci/api/mirror-sign",

            // 新后端 csh-api，单入口即可用，保留在主入口之后。
            "https://api.classsoftwarehub.cn/api/mirror-sign",

            // ⚠️ cshapi 这条可用；download.* 域名并不提供代签接口（返回 400），放到后面免得白走一次。
            //    后两条在部分网络下是 TLS 重置，但属于**快速失败**（亚秒级），不拖时间，留着
            //    —— 换网络/换地区它们才是主力。
            "https://cshapi.132614.xyz/api/mirror-sign",
            "https://submit.132614.xyz/api/mirror-sign",
            NodeBaseUrl + "/api/mirror-sign",
        };

        foreach (var endpoint in endpoints)
        {
            // 每个入口一条独立上限：sign.* 平时要 3.2 秒才回，某天要是不响应，
            // 不能让整次下载挂在这里等（共享 Http 的 Timeout 是 Infinite，只有这里能兜住）。
            using var perEndpoint = CancellationTokenSource.CreateLinkedTokenSource(ct);
            perEndpoint.CancelAfter(SignEndpointTimeoutMs);
            var token = perEndpoint.Token;

            try
            {
                using var response = await Http.GetAsync(endpoint + query, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    Core.AppLog.Info(LogTag, $"代签入口响应非成功｜入口={endpoint}｜HTTP={(int)response.StatusCode}｜处置=试下一条");
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                using var doc = System.Text.Json.JsonDocument.Parse(body);
                var root = doc.RootElement;

                if (root.TryGetProperty("success", out var ok) && ok.ValueKind == System.Text.Json.JsonValueKind.True
                    && root.TryGetProperty("url", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    var signed = u.GetString();
                    if (!string.IsNullOrWhiteSpace(signed))
                    {
                        Core.AppLog.Info(LogTag, $"自建加速签名成功｜方式=服务端代签｜入口={endpoint}");
                        return signed;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;                                  // 用户取消，照实往上抛
            }
            catch (OperationCanceledException)
            {
                Core.AppLog.Info(LogTag,
                    $"代签入口超时｜入口={endpoint}｜阈值={SignEndpointTimeoutMs / 1000} 秒｜处置=试下一条");
            }
            catch (Exception ex)
            {
                // ⚠️ 不能静默吞掉：之前就是因为这里什么都不记，
                //    “为什么 Win7 版能拿到签名、我们拿不到”完全无法定位。
                // ⚠️ **SSL 失败的真因在 InnerException 里** —— 外层永远只说“The SSL connection could not be established”。
                //    把整条链路都打出来，才能区分是证书、协议还是加密套件问题。
                var chain = new System.Text.StringBuilder(ex.GetType().Name + " - " + ex.Message);
                for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
                    chain.Append(" | ").Append(inner.GetType().Name).Append(": ").Append(inner.Message);

                Core.AppLog.Warn(LogTag, $"代签入口失败｜入口={endpoint}｜原因链={chain}");
            }
        }

        return null;
    }

    /// <summary>把签名记进缓存；到期时间取自 URL 里的 <c>e=</c>（Unix 秒），解析不出就按 12 分钟算。</summary>
    private static void RememberSigned(string githubUrl, string signedUrl)
    {
        var expiry = DateTime.UtcNow.AddMinutes(12);

        try
        {
            var query = new Uri(signedUrl).Query.TrimStart('?');
            foreach (var pair in query.Split('&'))
            {
                if (!pair.StartsWith("e=", StringComparison.Ordinal)) continue;

                if (long.TryParse(pair[2..], out var seconds))
                    expiry = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;

                break;
            }
        }
        catch { /* 解析失败就用默认值 */ }

        lock (Gate)
        {
            if (Cache.Count > 40) Cache.Clear();   // 别无限长
            Cache[githubUrl] = (signedUrl, expiry);
        }
    }

    /// <summary>
    /// 解析 <c>{"url":"https://download.classsoftwarehub.cn/d?u=…&amp;e=…&amp;s=…", "expiresAt":…, "ttl":900}</c>。
    /// 只认绝对 http(s) 地址 —— 拿到的必须是能直接抓的链接，别的都当失败。
    /// </summary>
    private static string? Parse(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            // 节点直接给 url；老的代签代理会多包一层 success（留着不吃亏）
            if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) return null;
            if (!root.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String) return null;

            var value = url.GetString();
            if (string.IsNullOrWhiteSpace(value)) return null;

            return Uri.TryCreate(value, UriKind.Absolute, out var parsed)
                   && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
                ? value
                : null;
        }
        catch
        {
            return null;
        }
    }
}
