namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 搜索结果文本的截断 —— 抽成纯函数是为了能单测。
/// <para>
/// 截断时检查代理对边界，不会把 emoji 这类字符切成半个。
/// </para>
/// </summary>
public static class SearchIndexText
{
    /// <summary>压缩空白后截断；超长时末尾补省略号，省略号不计入 <paramref name="max"/>。</summary>
    public static string Clip(string? value, int max = 90)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(value ?? "", @"\s+", " ").Trim();
        if (text.Length <= max) return text;
        if (max <= 0) return "…";

        var cut = max;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text.Substring(0, cut) + "…";
    }
}
