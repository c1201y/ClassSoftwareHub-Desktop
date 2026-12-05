using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.Docs;

/// <summary>一篇取自 CNEL 的文章：清单条目 + 已归一化的正文。</summary>
public sealed record CnelPost(DocArticle Article, string Markdown);

/// <summary>
/// CNEL 电教委员指南（https://www.cnel.top）的只读接口（2026-11-28）。
///
/// <para>
/// 主路径是 CNEL 开放接口 v1（<c>/api/open/v1</c>，Bearer 密钥）：
/// <c>/articles</c> 分页取清单（每页 100 条，带 meta.hasNextPage），
/// <c>/articles/{slug}</c> 单篇取正文（<c>body.markdown</c>，缺失时退到 <c>body.html</c>）。
/// 清单里已经带 <c>updatedAt</c>，与上一轮对得上就跳过这篇的正文请求 ——
/// 密钥是全应用共用的，配额按分钟与按天都有限（2026-11-28 实测：每分钟 60 次、每天 10000 次），
/// 稳定状态下每次同步只该花 1 个请求。
/// </para>
/// <para>
/// 旧接口 <c>/api/posts</c> 留作一层回退：它不需要密钥、正文跟着清单一起回来（一次 50 条、不能翻页）。
/// 开放接口不可用（密钥失效、接口改版、网络策略拦截）时自动走它，功能不因此中断。
/// </para>
/// <para>
/// ⛔ 正文是 Lake 编辑器导出的 HTML 混在 markdown 里，交渲染器之前必须过
/// <see cref="HtmlMarkdown.Normalize"/>；直接喂给 MarkdownDocParser 会把标签当正文显示。
/// </para>
/// </summary>
public static class CnelDocs
{
    public const string BaseUrl = "https://www.cnel.top";

    /// <summary>本机 id 前缀：<c>cnel-&lt;slug&gt;</c>，与官方文档的目录 id 不会撞。</summary>
    public const string IdPrefix = "cnel-";

    /// <summary>CNEL 的文章更新频率极低，三天同步一次足够（2026-11-28 定）。</summary>
    public static readonly TimeSpan SyncInterval = TimeSpan.FromDays(3);

    private const string OpenApi = BaseUrl + "/api/open/v1";

    /// <summary>
    /// CNEL 下发的公共只读密钥（2026-11-28）。它随安装包一起分发给所有用户，
    /// 因此按"公开值"对待：只读、有配额、⛔ 不写进日志、不显示在界面上。
    /// </summary>
    // 2026-12-05 换新密钥。
    // ⚠️ 明文常量会被解包提取 —— 这是客户端直连第三方接口的代价。
    //    长期应改成后端代理（客户端不持有密钥），这条记在 AGENTS 的待办里。
    private const string ApiKey =
        "cnel_live_2114a2663b543afae427574c.2-nWFCQbpJbdqZ0uf0nRbeQHKgzDVOeJIv8qC0TFcJQ.efb09875";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip
                                     | System.Net.DecompressionMethods.Deflate
                                     | System.Net.DecompressionMethods.Brotli,
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ClassSoftwareHub/1.2 docs-sync");
        return client;
    }

    public static string ArticleId(string slug) => IdPrefix + slug;

    /// <summary>从本机 id 反查 slug；不是 CNEL 的 id 返回空串。</summary>
    public static string SlugOf(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        return id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase) ? id[IdPrefix.Length..] : "";
    }

    /// <summary>文章在 CNEL 站上的地址（署名要求：出处要能点回原文）。</summary>
    public static string ArticleUrl(string slug) => $"{BaseUrl}/posts/{Uri.EscapeDataString(slug)}";

    /// <summary>
    /// 取全部文章。<paramref name="knownUpdated"/> 是上轮记下的 slug → updatedAt：
    /// 对得上的文章只更新清单、不重取正文，返回的 <see cref="CnelPost.Markdown"/> 为空串。
    /// 失败抛异常，由 <see cref="DocLibrary.SyncCnelAsync"/> 转成人话。
    /// </summary>
    public static async Task<List<CnelPost>> FetchAsync(
        IReadOnlyDictionary<string, string>? knownUpdated,
        CancellationToken ct)
    {
        try
        {
            return await FetchOpenAsync(knownUpdated, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn("docs", "CNEL 开放接口不可用，改用旧清单接口：" + ex.Message);
            return await FetchLegacyAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>单独取一篇（链接指向还没同步过的文章时用）；404 返回 null。</summary>
    public static async Task<CnelPost?> FetchOneAsync(string slug, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync(
                $"{OpenApi}/articles/{Uri.EscapeDataString(slug)}", ct).ConfigureAwait(false);

            return doc.RootElement.TryGetProperty("data", out var data)
                ? ParseOpenArticle(data, "")
                : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn("docs", $"CNEL 开放接口取文章 {slug} 失败，改用旧接口：{ex.Message}");
        }

        using var legacy = await GetJsonAsync(
            $"{BaseUrl}/api/posts/{Uri.EscapeDataString(slug)}", ct).ConfigureAwait(false);
        return legacy.RootElement.TryGetProperty("doc", out var item) ? ParsePost(item) : null;
    }

    // ── 开放接口 v1 ──────────────────────────────────────────────

    private static async Task<List<CnelPost>> FetchOpenAsync(
        IReadOnlyDictionary<string, string>? knownUpdated,
        CancellationToken ct)
    {
        var posts = new List<CnelPost>();

        for (var page = 1; page <= 20; page++)
        {
            using var doc = await GetJsonAsync(
                $"{OpenApi}/articles?page={page}&limit=100&sort=latest", ct).ConfigureAwait(false);

            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("CNEL 开放接口返回的内容无法识别");

            foreach (var item in list.EnumerateArray())
            {
                var slug = Str(item, "slug").Trim();
                if (slug.Length == 0) continue;

                var updated = Str(item, "updatedAt").Trim();
                if (updated.Length > 0
                    && knownUpdated is not null
                    && knownUpdated.TryGetValue(slug, out var seen)
                    && string.Equals(seen, updated, StringComparison.Ordinal))
                    continue;

                var post = await FetchBodyAsync(slug, updated, ct).ConfigureAwait(false);
                if (post is not null) posts.Add(post);
            }

            var hasNext = root.TryGetProperty("meta", out var meta)
                          && meta.ValueKind == JsonValueKind.Object
                          && meta.TryGetProperty("hasNextPage", out var next)
                          && next.ValueKind == JsonValueKind.True;
            if (!hasNext) break;
        }

        return posts;
    }

    /// <summary>单篇正文。失败只丢这一篇（下一篇继续），本机旧缓存与清单原样保留。</summary>
    private static async Task<CnelPost?> FetchBodyAsync(string slug, string updated, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync(
                $"{OpenApi}/articles/{Uri.EscapeDataString(slug)}", ct).ConfigureAwait(false);

            return doc.RootElement.TryGetProperty("data", out var data)
                ? ParseOpenArticle(data, updated)
                : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn("docs", $"CNEL 文章 {slug} 正文读取失败：{ex.Message}");
            return null;
        }
    }

    // ── 旧清单接口（回退） ────────────────────────────────────────

    /// <summary>
    /// <c>sort=latest</c> + <c>sort=updated</c> 两路合并（每条两路内容一致，按 slug 去重）。
    /// 一次 50 条、不能翻页，超过 50 篇时靠 <see cref="DocLibrary"/> 的合并累积兜底。
    /// </summary>
    private static async Task<List<CnelPost>> FetchLegacyAsync(CancellationToken ct)
    {
        var seen = new Dictionary<string, CnelPost>(StringComparer.OrdinalIgnoreCase);

        foreach (var sort in new[] { "latest", "updated" })
        {
            using var doc = await GetJsonAsync(
                $"{BaseUrl}/api/posts?sort={sort}&limit=50", ct).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty("docs", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("CNEL 文档接口返回的内容无法识别");

            foreach (var item in list.EnumerateArray())
            {
                var post = ParsePost(item);
                if (post is not null) seen[post.Article.Id] = post;
            }
        }

        return new List<CnelPost>(seen.Values);
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonDocument.Parse(json);
    }

    // ── 解析 ─────────────────────────────────────────────────────

    /// <summary>开放接口的单篇：<c>body.markdown</c> 优先，没有就转 <c>body.html</c>。</summary>
    private static CnelPost? ParseOpenArticle(JsonElement item, string updatedAt)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;

        var slug = Str(item, "slug").Trim();
        var title = Str(item, "title").Trim();
        if (slug.Length == 0 || title.Length == 0) return null;

        var markdown = "";
        if (item.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.Object)
        {
            markdown = Str(body, "markdown").Trim();
            if (markdown.Length == 0) markdown = Str(body, "html");
        }

        return Build(item, slug, title, updatedAt, markdown);
    }

    /// <summary>旧接口的清单条目：正文直接挂在 markdown 字段上。</summary>
    private static CnelPost? ParsePost(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;

        var slug = Str(item, "slug").Trim();
        var title = Str(item, "title").Trim();
        if (slug.Length == 0 || title.Length == 0) return null;

        return Build(item, slug, title, Str(item, "updatedAt").Trim(), Str(item, "markdown"));
    }

    private static CnelPost? Build(JsonElement item, string slug, string title, string updatedAt, string raw)
    {
        var markdown = HtmlMarkdown.Normalize(raw);
        if (markdown.Trim().Length == 0) return null;

        var article = new DocArticle
        {
            Id = ArticleId(slug),
            Title = title,
            Author = Authors(item),
            Summary = SummaryOf(item, markdown),
            Date = DateOf(item),
            Chapter = ChapterOf(item),
            Source = DocArticle.SourceCnel,
            Type = "markdown",
            File = "article.md",
            Files = new List<string> { "article.md" },
            Tags = TagsOf(item),
            UpdatedAt = updatedAt,
        };

        // 正文就是接口给的那份文本：用内容哈希当"内容有没有变过"的判据
        article.FileShas[article.File] = Sha256(markdown);

        return new CnelPost(article, markdown);
    }

    private static string Str(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object
        && item.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    /// <summary>联合作者按 "、" 连；作者表为空时退回单一 author。</summary>
    private static string Authors(JsonElement item)
    {
        var names = new List<string>();

        if (item.TryGetProperty("authors", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var one in list.EnumerateArray())
                AddName(names, one.ValueKind == JsonValueKind.Object ? Str(one, "name") : "");
        }

        if (names.Count == 0
            && item.TryGetProperty("author", out var author)
            && author.ValueKind == JsonValueKind.Object)
            AddName(names, Str(author, "name"));

        return string.Join("、", names);
    }

    private static void AddName(List<string> names, string name)
    {
        var value = name.Trim();
        if (value.Length > 0 && !names.Exists(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase)))
            names.Add(value);
    }

    private static string ChapterOf(JsonElement item) =>
        item.TryGetProperty("chapter", out var chapter) && chapter.ValueKind == JsonValueKind.Object
            ? Str(chapter, "title").Trim()
            : "";

    private static List<string> TagsOf(JsonElement item)
    {
        var tags = new List<string>();
        if (!item.TryGetProperty("tags", out var list) || list.ValueKind != JsonValueKind.Array)
            return tags;

        foreach (var tag in list.EnumerateArray())
        {
            var value = tag.ValueKind switch
            {
                JsonValueKind.String => tag.GetString() ?? "",
                JsonValueKind.Object => Str(tag, "name"),
                _ => "",
            };
            if (value.Trim().Length > 0) tags.Add(value.Trim());
        }

        return tags;
    }

    private static string DateOf(JsonElement item)
    {
        var text = Str(item, "publishedAt").Trim();
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value.ToString("yyyy-MM-dd")
            : "";
    }

    /// <summary>简介：接口的 excerpt 常常是空的，那就从正文第一行有内容的文字里截一段。</summary>
    private static string SummaryOf(JsonElement item, string markdown)
    {
        var excerpt = Str(item, "excerpt").Trim();
        if (excerpt.Length > 0) return Cut(excerpt, 120);

        foreach (var line in markdown.Split('\n'))
        {
            var text = line.Trim().TrimStart('#', '>', '-', '*', ' ').Trim();
            if (text.Length == 0) continue;
            if (text.StartsWith("![", StringComparison.Ordinal)) continue;
            if (text.StartsWith('|') || text.StartsWith("```", StringComparison.Ordinal)) continue;
            return Cut(text, 100);
        }

        return "";
    }

    private static string Cut(string text, int max) =>
        text.Length > max ? text[..max] + "…" : text;

    private static string Sha256(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
