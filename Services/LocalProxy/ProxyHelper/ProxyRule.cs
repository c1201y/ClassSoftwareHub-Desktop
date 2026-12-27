using System;
using System.Collections.Generic;
using System.IO.Enumeration;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Yarp.ReverseProxy.Forwarder;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 全局加速规则（2026-12-26 移植自图吧工具箱 TubaTools 的 SteamAccelerationCatalog / SteamAccelerationRouting，GPL-3.0）。
/// 规则数据来自同一份 Watt Toolkit 规则表的 GitHub 分组（Assets/ProxyRules/github-rules.json）。
/// </summary>
public sealed class ProxyRule
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string[] Domains { get; init; } = Array.Empty<string>();
    public string Forward { get; init; } = "";
    public string Sni { get; init; } = "";
    public string[] MatchPatterns { get; init; } = Array.Empty<string>();
    public string UserAgent { get; init; } = "";
    public int Order { get; init; }
    public int ProxyType { get; init; }
    public bool Available => ProxyType != 4;
}

public static class ProxyRuleCatalog
{
    public static IReadOnlyList<ProxyRule> LoadGithubRules()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("github-rules.json", StringComparison.OrdinalIgnoreCase));
        if (name is null) throw new InvalidOperationException("缺少全局加速规则文件。");

        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("无法读取全局加速规则文件。");
        using var doc = JsonDocument.Parse(stream);
        var rules = new List<ProxyRule>();
        if (doc.RootElement.TryGetProperty("rules", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                string Text(string key) => item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var domains = Text("ListenDomainNames")
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(d => Uri.CheckHostName(d) == UriHostNameType.Dns && !d.Contains('*'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (domains.Length == 0) continue;

                rules.Add(new ProxyRule
                {
                    Id = Text("Id"),
                    Name = Text("Name"),
                    Domains = domains,
                    Forward = Text("ForwardDomainNames"),
                    Sni = Text("FakeServerName"),
                    MatchPatterns = Text("MatchDomainNames")
                        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    UserAgent = Text("FakeUserAgent"),
                    Order = item.TryGetProperty("Order", out var order) && order.ValueKind == JsonValueKind.Number ? order.GetInt32() : 0,
                    ProxyType = item.TryGetProperty("ProxyType", out var proxyType) && proxyType.ValueKind == JsonValueKind.Number ? proxyType.GetInt32() : 0,
                });
            }
        }

        return rules;
    }
}

public static class ProxyRuleRouting
{
    public static ProxyRule? Select(IEnumerable<ProxyRule> rules, string host, string path)
        => rules.Where(r => r.Available && r.Domains.Contains(host, StringComparer.OrdinalIgnoreCase))
            .Select(r => (Rule: r, Specificity: Match(r, host, path)))
            .Where(m => m.Specificity >= 0)
            .OrderByDescending(m => m.Specificity)
            .ThenBy(m => m.Rule.Order)
            .ThenBy(m => m.Rule.Id, StringComparer.Ordinal)
            .Select(m => m.Rule)
            .FirstOrDefault();

    private static int Match(ProxyRule rule, string host, string path)
    {
        if (rule.MatchPatterns.Length == 0) return 0;
        var best = -1;
        foreach (var pattern in rule.MatchPatterns)
        {
            var scheme = pattern.IndexOf("://", StringComparison.Ordinal);
            if (scheme < 0)
            {
                if (FileSystemName.MatchesSimpleExpression(pattern, host, true)) best = Math.Max(best, 0);
                continue;
            }

            var slash = pattern.IndexOf('/', scheme + 3);
            var domain = slash < 0 ? pattern[(scheme + 3)..] : pattern[(scheme + 3)..slash];
            var urlPath = slash < 0 ? "/" : pattern[slash..];
            var pathMatch = FileSystemName.MatchesSimpleExpression(urlPath, path, false)
                || (!urlPath.EndsWith('*') && FileSystemName.MatchesSimpleExpression(urlPath.TrimEnd('/') + "/*", path, false));
            if (FileSystemName.MatchesSimpleExpression(domain, host, true) && pathMatch)
                best = Math.Max(best, 1 + urlPath.Count(c => c != '*' && c != '?'));
        }
        return best;
    }
}

internal sealed class ProxyRequestTransformer(ProxyRule rule) : HttpTransformer
{
    public override async ValueTask TransformRequestAsync(HttpContext context, HttpRequestMessage request, string prefix, CancellationToken cancellationToken)
    {
        await base.TransformRequestAsync(context, request, prefix, cancellationToken);
        request.Headers.Host = context.Request.Host.Host;
        if (!string.IsNullOrWhiteSpace(rule.UserAgent))
        {
            request.Headers.Remove("User-Agent");
            request.Headers.TryAddWithoutValidation("User-Agent", rule.UserAgent.Replace("${origin}", context.Request.Headers.UserAgent.ToString(), StringComparison.Ordinal));
        }

        foreach (var header in new[] { "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Forwarded-Prefix" })
            request.Headers.Remove(header);
    }
}
