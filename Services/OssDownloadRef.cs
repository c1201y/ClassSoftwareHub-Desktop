using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services.License;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 本站对象存储的下载引用解析：把清单里的 <c>oss://对象键</c> 换成一条**真能下载**的地址。
///
/// <para>
/// 为什么需要这一层：投稿向导把文件直传 OSS 后，回填进软件数据的是<b>对象键</b>
/// （形如 <c>oss://upload/2026/11/xxx.zip</c>），不是公开直链 —— 桶是私有的，
/// 直接打开一律 403。服务端为此留了一道「短时票据闸门」：
/// </para>
/// <list type="number">
///   <item><c>POST /api/dl-ticket</c>（带对象键与设备指纹）换一张票据，返回可 GET 的地址；</item>
///   <item><c>GET /api/dl?k=…&amp;e=…&amp;h=…&amp;s=…</c> 用票据取文件，票据自带时效。</item>
/// </list>
///
/// <para>
/// ⛔ 2026-11-27 之前客户端<strong>没有这一层</strong>：<c>oss://</c> 被原样交给 <see cref="HttpClient"/>，
/// 它不认识 <c>oss</c> 协议 → 每条候选都失败 → 详情页点下载必然下载不了。
/// 站点侧（<c>src/gallery/ossDownload.ts</c>）早就有了，桌面端是唯一缺口。
/// </para>
///
/// <para>
/// ⚠️ 票据是<b>短时</b>的（默认 15 分钟，按体积分层），且按设备计每日额度 ——
/// 所以每次下载都现换，不缓存复用。换不到票时要把原因原样带给用户，
/// 不要静默退回“下载失败”四个字。
/// </para>
/// </summary>
public static class OssDownloadRef
{
    /// <summary>清单里本站对象存储引用的前缀。</summary>
    public const string Scheme = "oss://";

    private static readonly HttpClient Http = new(new AuthHandler(new HttpClientHandler
    {
        AllowAutoRedirect = true,
    }))
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    /// <summary>这个地址是不是本站对象存储的引用（<c>oss://…</c>）。</summary>
    public static bool IsOssRef(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && url.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>从 <c>oss://</c> 引用里取出对象键（去掉前缀与查询串）。</summary>
    public static string KeyOf(string url)
    {
        if (!IsOssRef(url)) return url;

        var key = url[Scheme.Length..].TrimStart('/');
        var cut = key.IndexOfAny(new[] { '?', '#' });
        return cut >= 0 ? key[..cut] : key;
    }

    /// <summary>
    /// 从 <c>oss://</c> 引用猜文件名（对象键的最后一段）。
    /// 票据地址是 <c>/api/dl?k=…</c>，从它身上取不到扩展名，所以要在换票前先算好。
    /// </summary>
    public static string? FileNameOf(string url)
    {
        try
        {
            var name = Path.GetFileName(KeyOf(url));
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 把 <c>oss://</c> 引用换成可下载地址；不是 <c>oss://</c> 时原样返回（普通直链不该被这条链路碰）。
    /// </summary>
    /// <exception cref="InvalidOperationException">所有入口都换不到票据时抛出，消息可直接给用户看。</exception>
    public static async Task<string> ResolveAsync(string url, CancellationToken ct = default)
    {
        if (!IsOssRef(url)) return url;

        var key = KeyOf(url);
        AppLog.Step("download-oss", $"本站文件引用 → 换下载票据（对象键 {key}）");

        Exception? lastError = null;
        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            try
            {
                var ticket = await RequestTicketAsync(baseUrl, key, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(ticket))
                {
                    AppLog.Step("download-oss", $"票据已拿到（入口 {baseUrl}）");
                    ShellConfig.RememberSubmitEndpoint(baseUrl);
                    return ticket;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                AppLog.Warn("download-oss", $"入口 {baseUrl} 换票失败（{ex.Message}）→ 换下一个");
            }
        }

        // 把服务端说过的话带出去（"今天的下载额度已用完" / "下载服务未配置"），
        // 比"下载失败"有用；用户据此知道是等一下再试还是去网页端。
        var reason = lastError?.Message;
        throw new InvalidOperationException(
            string.IsNullOrWhiteSpace(reason)
                ? "暂时无法为本站文件换取下载地址，请稍后重试，或到网站下载。"
                : reason,
            lastError);
    }

    /// <summary>向一个入口换票。</summary>
    private static async Task<string?> RequestTicketAsync(string baseUrl, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/dl-ticket")
        {
            // fp 与站点端一致：服务端按设备算每日额度，缺了会被当成匿名设备
            Content = JsonContent.Create(new { key, fp = DeviceFingerprint.Value }),
        };

        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException(
                ReadError(body) ?? "今天的下载额度已用完，请明天再试，或到网站下载。");

        if (!response.IsSuccessStatusCode)
        {
            // 服务端把原因写在正文里，直接带出去比「HTTP 403」有用得多
            throw new InvalidOperationException(
                ReadError(body) ?? $"领取下载票据失败（HTTP {(int)response.StatusCode}）。");
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False)
                throw new InvalidOperationException(ReadError(body) ?? "服务端拒绝了这条下载请求。");

            if (root.TryGetProperty("url", out var urlEl) && urlEl.GetString() is { Length: > 0 } link)
            {
                // 只认 https：这条地址要交给 HttpClient 与界面，别的协议没有理由出现
                if (!link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("服务端返回的下载地址不是 https，已停止下载。");

                return link;
            }
        }
        catch (JsonException)
        {
            // 不是 JSON：当成换票失败，交给上层换下一个入口
        }

        throw new InvalidOperationException("换票响应里没有下载地址。");
    }

    /// <summary>取正文里的 <c>error</c> 字段并压成一行短话。</summary>
    private static string? ReadError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var el) && el.GetString() is { Length: > 0 } text)
                return Summarize(text);
        }
        catch (JsonException)
        {
            // 落到下面的纯文本处理
        }

        return Summarize(body);
    }

    /// <summary>把正文压成一行短话（正文可能很长，界面与日志都不该铺一整篇）。</summary>
    private static string Summarize(string text)
    {
        var trimmed = text.Trim().Replace("\r", " ").Replace("\n", " ");
        return trimmed.Length > 120 ? trimmed[..120] + "…" : trimmed;
    }
}
