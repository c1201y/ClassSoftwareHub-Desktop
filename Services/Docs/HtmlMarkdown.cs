using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ClassSoftwareHub.Desktop.Services.Docs;

/// <summary>
/// CNEL 正文归一化：把「HTML 混在 Markdown 里」的正文转成纯 Markdown。
///
/// <para>
/// 他们的编辑器导出的正文本质是 HTML 快照（全文一千八百多个 span、两百多个 img、还有 ul / table / details），
/// 直接交给 <see cref="MarkdownDocParser"/> 会把整段标签当普通文字显示。
/// 这里只做转换、不做取舍：认得的标签转成对应 Markdown，认不得的剥掉标签保留文字 ——
/// 和 <see cref="DocInline"/> 一样，宁可不美化，也不能把字吞掉。
/// </para>
/// <para>
/// 语料实测所有标签都在同一行内开闭（没有跨行标签），所以按行处理即可；
/// 空行、``` 代码块原样保留（代码块里的尖括号不碰）。
/// </para>
/// </summary>
public static class HtmlMarkdown
{
    private static readonly Regex CodeRunRx = new(
        @"<code\b[^>]*>(.*?)</code>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex BreakRx =
        new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ImageRx =
        new(@"<img\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnchorRx = new(
        @"<a\b([^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex TableRx = new(
        @"<table\b[^>]*>.*?</table>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex RowRx = new(
        @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex CellRx = new(
        @"<t[dh]\b[^>]*>(.*?)</t[dh]>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ParagraphCloseRx =
        new(@"</p>\s*(?=</(?:li|td|th|tr)>)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BlockCloseRx =
        new(@"</(?:p|div|blockquote)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HeadingOpenRx = new(
        @"<h([1-6])\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HeadingCloseRx =
        new(@"</h[1-6]\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ListOrderedRx =
        new(@"<ol\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ListMarkRx =
        new(@"<(/?)(ul|ol)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ItemOpenRx =
        new(@"<li\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ItemCloseRx =
        new(@"</li\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BoldRx =
        new(@"</?(?:strong|b)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ItalicRx =
        new(@"</?(?:em|i)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StrikeRx =
        new(@"</?(?:del|s|strike)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SummaryOpenRx =
        new(@"<summary\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SummaryCloseRx =
        new(@"</summary\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex QuoteRx =
        new(@"</?blockquote\b[^>]*>|<details\b[^>]*>|</details\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BoldSpanRx = new(
        @"<(?:strong|b)\b[^>]*>(.*?)</(?:strong|b)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex ItalicSpanRx = new(
        @"<(?:em|i)\b[^>]*>(.*?)</(?:em|i)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex StrikeSpanRx = new(
        @"<(?:del|s|strike)\b[^>]*>(.*?)</(?:del|s|strike)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex BlockBreakRx = new(
        @"</(?:p|div|li)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TagRx =
        new(@"</?[a-zA-Z][a-zA-Z0-9-]*[^>]*>", RegexOptions.Compiled);

    private static readonly Regex HiddenBlockRx = new(
        @"<(?:style|script)\b[^>]*>[\s\S]*?</(?:style|script)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ListGapRx = new(@"^(\s*)([-*]|\d+\.)[ \t]{2,}", RegexOptions.Compiled);

    /// <summary>源文把序号也塞进粗体里（<c>**2. **正文</c>）：序号挪到粗体外面，和上一条对齐。</summary>
    private static readonly Regex NumberedBoldRx = new(@"^\*\*(\d+[.、])\s*\*\*", RegexOptions.Compiled);

    private static readonly Regex ExtraSpacesRx = new(@"(?<=\S) {2,}", RegexOptions.Compiled);

    private static readonly Regex EntityRx =
        new(@"&(#x?[0-9a-fA-F]+|[a-zA-Z][a-zA-Z0-9]*);", RegexOptions.Compiled);

    private static readonly Regex InnerSpacesRx = new(@"[ \t]+", RegexOptions.Compiled);

    private static readonly Regex ManyBlankRx = new(@"\n{3,}", RegexOptions.Compiled);

    /// <summary>把 CNEL 返回的 markdown 归一化成我们解析器认得的纯 Markdown。</summary>
    public static string Normalize(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var output = new List<string>(lines.Length + 16);

        var inFence = false;
        var fence = "";

        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();

            if (!inFence && (trimmed.StartsWith("```", StringComparison.Ordinal)
                             || trimmed.StartsWith("~~~", StringComparison.Ordinal)))
            {
                inFence = true;
                fence = trimmed[..3];
                output.Add(line);
                continue;
            }

            if (inFence)
            {
                if (trimmed.StartsWith(fence, StringComparison.Ordinal)) inFence = false;
                output.Add(line);
                continue;
            }

            if (line.IndexOf('<') < 0 && line.IndexOf('&') < 0)
            {
                output.Add(line);
                continue;
            }

            output.AddRange(NormalizeLine(line));
        }

        var text = string.Join("\n", output).TrimEnd();
        text = ManyBlankRx.Replace(text, "\n\n");
        return text;
    }

    // ── 行内 ─────────────────────────────────────────────────────

    private static List<string> NormalizeLine(string line)
    {
        var result = new List<string>();

        // 表格是整行结构（含大量嵌套标签），先单独摊平，再处理前后的普通文字
        var tableAt = line.IndexOf("<table", StringComparison.OrdinalIgnoreCase);
        if (tableAt >= 0)
        {
            var match = TableRx.Match(line);
            var prefix = NormalizeInline(line[..(match.Success ? match.Index : tableAt)]);
            var suffix = match.Success ? NormalizeInline(line[(match.Index + match.Length)..]) : "";

            AppendPieces(result, prefix);
            if (match.Success) result.AddRange(TableToMarkdown(match.Value));
            AppendPieces(result, suffix);
            return result;
        }

        AppendPieces(result, NormalizeInline(line));
        return result;
    }

    private static void AppendPieces(List<string> output, string text)
    {
        if (text.Length == 0) return;
        foreach (var piece in text.Split('\n')) output.Add(RepairPiece(piece));
    }

    /// <summary>
    /// 单行收尾：清掉跨行切断后留下的空标记。
    ///
    /// <para>
    /// 源文里经常出现 <c>&lt;strong&gt;…&lt;br /&gt;…&lt;/strong&gt;</c> 这类跨换行的强调，
    /// 转成 Markdown 后会在行首 / 行尾各留半个 <c>**</c>。行内的 <see cref="CloseAcrossBreaks"/>
    /// 已经按换行把强调拆开；这里只兜底处理源文本身就不配对的标签 —— 与其显示一串星号，不如不要这点粗体。
    /// </para>
    /// </summary>
    private static string RepairPiece(string piece)
    {
        var value = piece.TrimEnd();
        if (value.Length == 0) return "";

        value = value.Replace("****", "", StringComparison.Ordinal);

        if (CountOf(value, "**") % 2 != 0) value = value.Replace("**", "", StringComparison.Ordinal);

        value = value.TrimStart('\t');
        value = ListGapRx.Replace(value, "$1$2 ");
        value = NumberedBoldRx.Replace(value, "$1 ");
        value = ExtraSpacesRx.Replace(value, " ");
        return value;
    }

    private static int CountOf(string text, string token)
    {
        var count = 0;
        var at = 0;
        while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += token.Length;
        }

        return count;
    }

    private static string NormalizeInline(string text)
    {
        if (text.Length == 0) return text;
        text = HiddenBlockRx.Replace(text, "");

        // <code> 里的内容不参与标签剥离，先占位，最后套回行内代码
        var code = new List<string>();
        text = CodeRunRx.Replace(text, match =>
        {
            code.Add(TagRx.Replace(match.Groups[1].Value, ""));
            return "\u0001" + (code.Count - 1) + "\u0001";
        });

        // 跨换行的强调先按换行拆开（**A<br/>B** → **A**<br/>**B**），否则行首行尾会剩半个标记
        text = CloseAcrossBreaks(text, BoldSpanRx, "**");
        text = CloseAcrossBreaks(text, ItalicSpanRx, "*");
        text = CloseAcrossBreaks(text, StrikeSpanRx, "~~");

        text = BreakRx.Replace(text, "\n");

        text = ImageRx.Replace(text, match =>
        {
            var src = Attr(match.Value, "src");
            if (src.Length == 0) return "";
            return "\n![" + Attr(match.Value, "alt") + "](" + src + ")\n";
        });

        text = AnchorRx.Replace(text, match =>
        {
            var href = Attr(match.Groups[1].Value, "href");
            var inner = EntityRx.Replace(TagRx.Replace(match.Groups[2].Value, ""), DecodeEntity);
            return href.Length == 0 ? inner : "[" + inner + "](" + href + ")";
        });

        text = HeadingOpenRx.Replace(text, match =>
            "\n" + new string('#', match.Groups[1].Value[0] - '0') + " ");
        text = HeadingCloseRx.Replace(text, "\n");

        text = SummaryOpenRx.Replace(text, "\n**");
        text = SummaryCloseRx.Replace(text, "**\n");
        text = QuoteRx.Replace(text, "");

        // 段落边界：<p> 收尾换成空行；跟在 </li> / 表格单元格前的收尾不算段落
        text = ParagraphCloseRx.Replace(text, "");
        text = BlockCloseRx.Replace(text, "\n\n");

        var ordered = ListOrderedRx.IsMatch(text);
        text = ListMarkRx.Replace(text, "\n");
        text = ItemOpenRx.Replace(text, ordered ? "\n1. " : "\n- ");
        text = ItemCloseRx.Replace(text, "");

        text = BoldRx.Replace(text, "**");
        text = ItalicRx.Replace(text, "*");
        text = StrikeRx.Replace(text, "~~");

        text = TagRx.Replace(text, "");

        for (var i = 0; i < code.Count; i++)
            text = text.Replace("\u0001" + i + "\u0001", "`" + code[i] + "`", StringComparison.Ordinal);

        return EntityRx.Replace(text, DecodeEntity);
    }

    /// <summary>把强调标签内部的换行点（br / 段落收尾）改成「先收尾、再重开」，保住整段强调。</summary>
    private static string CloseAcrossBreaks(string text, Regex spanRx, string mark) =>
        spanRx.Replace(text, match =>
        {
            var inner = match.Groups[1].Value;
            if (inner.IndexOf('<') < 0) return mark + inner + mark;

            inner = BreakRx.Replace(inner, hit => mark + hit.Value + mark);
            inner = BlockBreakRx.Replace(inner, hit => mark + hit.Value + mark);
            return mark + inner + mark;
        });

    // ── 表格 ─────────────────────────────────────────────────────

    private static IEnumerable<string> TableToMarkdown(string html)
    {
        var rows = new List<List<string>>();

        foreach (Match row in RowRx.Matches(html))
        {
            var cells = new List<string>();
            foreach (Match cell in CellRx.Matches(row.Groups[1].Value))
                cells.Add(CellText(cell.Groups[1].Value));
            if (cells.Count > 0) rows.Add(cells);
        }

        if (rows.Count == 0) yield break;

        var columns = 0;
        foreach (var row in rows) columns = Math.Max(columns, row.Count);
        if (columns == 0) yield break;

        yield return TableRow(rows[0], columns);

        var separator = new StringBuilder("|");
        for (var c = 0; c < columns; c++) separator.Append(" --- |");
        yield return separator.ToString();

        for (var r = 1; r < rows.Count; r++) yield return TableRow(rows[r], columns);
    }

    private static string TableRow(List<string> cells, int columns)
    {
        var sb = new StringBuilder("|");
        for (var c = 0; c < columns; c++)
        {
            var text = c < cells.Count ? cells[c] : "";
            sb.Append(' ').Append(text.Replace("|", "\\|")).Append(" |");
        }

        return sb.ToString();
    }

    /// <summary>单元格里不能有换行：br / 段落一律换成空格，标签剥掉。</summary>
    private static string CellText(string html)
    {
        var text = HiddenBlockRx.Replace(BreakRx.Replace(html, " "), "");
        text = Regex.Replace(text, @"</?(?:p|div)\b[^>]*>", " ", RegexOptions.IgnoreCase);
        text = TagRx.Replace(text, "");
        text = EntityRx.Replace(text, DecodeEntity);
        return InnerSpacesRx.Replace(text, " ").Trim();
    }

    // ── 属性与实体 ───────────────────────────────────────────────

    private static string Attr(string tag, string name)
    {
        var match = Regex.Match(tag, name + @"\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase);
        if (!match.Success) return "";
        return match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
    }

    private static string DecodeEntity(Match match)
    {
        var body = match.Groups[1].Value;

        if (body.StartsWith('#'))
        {
            var hex = body.Length > 1 && (body[1] is 'x' or 'X');
            var digits = hex ? body[2..] : body[1..];
            var style = hex ? System.Globalization.NumberStyles.HexNumber
                            : System.Globalization.NumberStyles.Integer;
            if (int.TryParse(digits, style, System.Globalization.CultureInfo.InvariantCulture, out var code)
                && code is > 0 and <= 0x10FFFF)
                return char.ConvertFromUtf32(code);
            return match.Value;
        }

        return body.ToLowerInvariant() switch
        {
            "nbsp" => " ",
            "ensp" => " ",
            "emsp" => " ",
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            "apos" => "'",
            "mdash" => "—",
            "ndash" => "–",
            "hellip" => "…",
            "ldquo" => "“",
            "rdquo" => "”",
            "lsquo" => "‘",
            "rsquo" => "’",
            "middot" => "·",
            "times" => "×",
            "divide" => "÷",
            "deg" => "°",
            _ => match.Value,
        };
    }
}