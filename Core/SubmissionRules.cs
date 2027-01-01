using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClassSoftwareHub.Desktop.Core;

internal static class SubmissionRules
{
    /// <summary>校验值里可能带着「SHA-256:」前缀或空格，统一成纯十六进制。</summary>
    public static string NormalizeHash(string raw)
    {
        var text = (raw ?? "").Trim();
        text = Regex.Replace(text, @"^(md5|sha-?1|sha-?224|sha-?256|sha-?384|sha-?512)\s*[:=]?\s*", "",
            RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "^0x", "", RegexOptions.IgnoreCase);
        return Regex.Replace(text, @"[\s:]", "");
    }

    private static readonly int[] HashLengths = { 32, 40, 56, 64, 96, 128 };

    internal static bool IsHashLike(string value)
        => Regex.IsMatch(value, "^[0-9a-fA-F]+$") && HashLengths.Contains(value.Length);

    // 自动识别时省略 kind，避免改变协议的默认推断行为。
    internal static Dictionary<string, object?> Download(string platform, string note, string size,
        string url, string rawHash, string kind)
    {
        var entry = new Dictionary<string, object?>
        {
            ["platform"] = platform.Trim(),
            ["note"] = note.Trim(),
            ["size"] = size.Trim(),
            ["url"] = url.Trim(),
        };
        var hash = NormalizeHash(rawHash);
        if (hash.Length > 0) entry["hash"] = hash;
        if (kind.Length > 0) entry["kind"] = kind;
        return entry;
    }

    internal static (string Name, string Text)? BuildSubmissionFile(Dictionary<string, object?>? data,
        DateTime now, Func<string, bool> exists)
    {
        if (data is null) return null;
        var id = data.TryGetValue("id", out var value) ? value?.ToString() ?? "submission" : "submission";
        if (id.Trim().Length == 0) id = "submission";
        id = id.Trim();

        var time = now.ToString("yyyy-MM-dd HH:mm:ss");
        var body = new Dictionary<string, object?>(data)
        {
            ["_提交时间"] = time,
            ["_原始ID冲突"] = exists(id) ? true : null,
        };
        var fileName = $"{id}-{now:yyyyMMdd-HHmmss}.json";
        return (fileName, JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true }));
    }
}
