using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ModuleMap
{
    private static readonly Regex RowRx = new(@"<tr>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex CellRx = new(@"<td[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TagRx = new(@"<[^>]+>", RegexOptions.Compiled);

    private readonly Dictionary<string, HashSet<string>> owners = new();
    private readonly Dictionary<string, HashSet<string>> mentions = new();

    public void Record(string file, SyntaxNode root)
    {
        foreach (var declaration in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            var type = declaration.Identifier.ValueText;
            if (!owners.TryGetValue(type, out var paths)) owners[type] = paths = new();
            paths.Add(file);
        }
        mentions[file] = root.DescendantNodes().OfType<SimpleNameSyntax>()
            .Select(x => x.Identifier.ValueText).ToHashSet();
    }

    public int Generate(string[] files, bool write)
    {
        const string output = "docs/MODULE_INDEX.md";
        var rows = ReadImpactRows();
        var groups = rows.Select(r => new Regex(string.Join("|", r[4].Split(',')), RegexOptions.CultureInvariant)).ToArray();
        var links = files.ToDictionary(p => p, _ => new SortedSet<string>(StringComparer.Ordinal));
        var inbound = files.ToDictionary(p => p, _ => new SortedSet<string>(StringComparer.Ordinal));
        foreach (var (file, symbols) in mentions)
            foreach (var symbol in symbols)
                if (owners.TryGetValue(symbol, out var targets))
                    foreach (var target in targets.Where(t => t != file))
                    {
                        links[file].Add(target);
                        inbound[target].Add(file);
                    }
        var buckets = rows.Select(_ => new List<string>()).ToArray();
        foreach (var file in files)
        {
            var index = Array.FindIndex(groups, rx => rx.IsMatch(file));
            if (index < 0) { Console.Error.WriteLine("No impact owner: " + file); return 1; }
            buckets[index].Add(file);
        }
        string Link(string p) => $"[{p}](../{p})";
        string ListLinks(IEnumerable<string> paths) => string.Join("、", paths.Select(Link));
        var text = new StringBuilder();
        text.AppendLine("# 模块索引\n");
        text.AppendLine($"覆盖 {files.Length} 个产品 C# 和 XAML 文件，分为 {rows.Length} 组。先按功能查入口，再按编号查[关联验收](CHANGE_IMPACT.md)。工具注册见 [ToolCatalog](../Data/ToolDef.cs)，导航见 [NavigateTagCore](../Pages/ShellPage.xaml.cs)。其他构建、网页与发布入口见[接手导航](START_HERE.md)。\n");
        text.AppendLine("下表按类型标识符静态匹配，仅列跨模块线索。同名、分部类可能多报，反射、字符串路由、绑定和条件编译可能漏报。查具体方法时同时搜 XAML 事件、工具 Id 与设置键。由 tools/source-audit 生成，请勿手改。\n");
        var table = new StringBuilder("<table class=\"mica-table\"><tbody><tr><th>编号</th><th>功能</th><th>首查文件</th><th style=\"text-align:right\">文件数</th></tr>");
        for (int i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            if (!buckets[i].Contains(r[2])) throw new InvalidDataException($"Wrong module entry {r[0]} {r[2]}");
            table.Append($"<tr><td>{r[0]}</td><td>{r[1]}</td><td>{r[2]}</td><td style=\"text-align:right\">{buckets[i].Count}</td></tr>");
        }
        text.AppendLine(table.Append("</tbody></table>").ToString());
        for (int i = 0; i < rows.Length; i++)
        {
            var bucket = buckets[i];
            var r = rows[i];
            text.AppendLine($"\n## {r[0]}\n\n**{r[1]}**　{r[3]}\n");
            text.AppendLine("入口与实现\n\n" + ListLinks(bucket));
            string Related(Dictionary<string, SortedSet<string>> map) {
                var related = bucket.SelectMany(p => map[p]).ToHashSet();
                return string.Join("、", rows.Where((_, n) => n != i && buckets[n].Any(related.Contains))
                    .Select(other => $"[{other[0]} {other[1]}](#{other[0].ToLowerInvariant()})"));
            }
            var callers = Related(inbound);
            var targets = Related(links);
            if (callers.Length > 0) text.AppendLine("\n引用本组的模块　" + callers);
            if (targets.Length > 0) text.AppendLine("\n本组引用的模块　" + targets);
        }
        var value = text.ToString().ReplaceLineEndings("\n");
        if (write) File.WriteAllText(output, value, new UTF8Encoding(true));
        if (!File.Exists(output) || File.ReadAllText(output).ReplaceLineEndings("\n") != value)
        {
            Console.Error.WriteLine("Module map changed. Regenerate with --write-map and review CHANGE_IMPACT.md.");
            return 1;
        }
        Console.WriteLine($"Module map OK: {files.Length} files / {rows.Length} modules");
        return 0;
    }

    /// <summary>读 CHANGE_IMPACT.md 的 mica 表格。单元格里的 &lt; 与 _ 会被包进 span，先剥标签再反转义才能还原匹配规则。</summary>
    private static string[][] ReadImpactRows()
    {
        var html = File.ReadAllText("docs/CHANGE_IMPACT.md");
        var rows = RowRx.Matches(html)
            .Select(m => CellRx.Matches(m.Groups[1].Value))
            .Where(cells => cells.Count > 0)
            .Select(cells => cells.Select(c => WebUtility.HtmlDecode(TagRx.Replace(c.Groups[1].Value, "")).Trim()).ToArray())
            .ToArray();
        if (rows.Length == 0 || rows.Any(r => r.Length != 5) || rows.DistinctBy(r => r[0]).Count() != rows.Length)
            throw new InvalidDataException("Invalid impact table.");
        return rows;
    }
}
