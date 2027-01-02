using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

// Lightweight syntax ratchet, not a semantic analyzer. Existing cross-layer adapters are explicit
// exceptions; new imports and new empty catches cannot silently expand the debt.
internal sealed class Governance(bool collectAdvisories)
{
    internal const int FileLimit = 1000;
    internal const string BaselinePath = "tools/source-audit/governance-baseline.json";
    private readonly SortedDictionary<string, int> lines = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> emptyCatches = new(StringComparer.Ordinal);
    private readonly SortedSet<string> boundaryImports = new(StringComparer.Ordinal);
    private readonly List<MethodMetric> methods = new();
    private int commentOnlyCatches;
    private readonly List<(string Kind, string Site)> xamlHints = new();
    private static readonly Regex Color = new(@"^#(?:[0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> ColorAttributes = new(StringComparer.Ordinal)
    { "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "Color" };
    private static readonly HashSet<string> TextAttributes = new(StringComparer.Ordinal)
    { "Text", "Header", "Description", "Content", "Title", "PlaceholderText", "ToolTip" };
    private static readonly HashSet<int> CommonSpacing = new() { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 40, 44, 48 };

    internal void RecordCSharp(string path, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        lines[path] = tree.GetText().Lines.Count;
        var silent = root.DescendantNodes().OfType<CatchClauseSyntax>().Where(c => c.Block.Statements.Count == 0).ToArray();
        if (silent.Length != 0) emptyCatches[path] = silent.Length;
        commentOnlyCatches += silent.Count(c => c.Block.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)));
        foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var name = directive.Name?.ToString().Replace("global::", "", StringComparison.Ordinal);
            if (name is not null && IsRestrictedImport(path, name)) boundaryImports.Add(path + " | " + name);
        }
        if (!collectAdvisories) return;
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Body is null && method.ExpressionBody is null) continue;
            var span = method.GetLocation().GetLineSpan();
            // Ignore separate local function and lambda bodies; count the containing method's own control flow.
            var nodes = method.DescendantNodes(n => n is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)).ToArray();
            int nesting = nodes.Length == 0 ? 0 : nodes.Max(n => n.Ancestors().TakeWhile(a => a != method).Count(IsNesting));
            int complexity = 1 + nodes.Count(IsDecision);
            methods.Add(new(path + ":" + (span.StartLinePosition.Line + 1) + " " + method.Identifier.ValueText,
                span.EndLinePosition.Line - span.StartLinePosition.Line + 1, method.ParameterList.Parameters.Count, nesting, complexity));
        }
    }

    private static bool Within(string name, string ns) => name == ns || name.StartsWith(ns + ".", StringComparison.Ordinal);

    private static bool IsRestrictedImport(string path, string name)
    {
        if (path.StartsWith("Core/", StringComparison.Ordinal))
            return Within(name, "ClassSoftwareHub.Desktop.Services") || Within(name, "ClassSoftwareHub.Desktop.Pages")
                || Within(name, "ClassSoftwareHub.Desktop.Views") || Within(name, "ClassSoftwareHub.Desktop.Controls")
                || Within(name, "Microsoft.UI") || Within(name, "Windows.UI")
                || Within(name, "System.IO") || Within(name, "System.Net");
        if (path.StartsWith("Services/", StringComparison.Ordinal))
            return Within(name, "ClassSoftwareHub.Desktop.Pages") || Within(name, "ClassSoftwareHub.Desktop.Views")
                || Within(name, "ClassSoftwareHub.Desktop.Controls");
        return false;
    }

    private static bool IsNesting(SyntaxNode n) => n is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
        or ForEachVariableStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax
        or TryStatementSyntax or CatchClauseSyntax or LockStatementSyntax or UsingStatementSyntax;

    // A practical proxy for cyclomatic complexity, not a control-flow graph metric.
    private static bool IsDecision(SyntaxNode n) => n is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
        or ForEachVariableStatementSyntax or WhileStatementSyntax or DoStatementSyntax or CaseSwitchLabelSyntax
        or CasePatternSwitchLabelSyntax or CatchClauseSyntax or ConditionalExpressionSyntax or SwitchExpressionArmSyntax
        || n.IsKind(SyntaxKind.LogicalAndExpression) || n.IsKind(SyntaxKind.LogicalOrExpression)
        || n.IsKind(SyntaxKind.CoalesceExpression);

    internal void RecordXaml(string path, string text)
    {
        lines[path] = SourceText.From(text).Lines.Count;
        if (!collectAdvisories) return;
        try
        {
            using var input = new StringReader(text);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var xml = XDocument.Load(reader, LoadOptions.SetLineInfo);
            foreach (var element in xml.Descendants())
            {
                var site = path + ":" + ((IXmlLineInfo)element).LineNumber;
                foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
                {
                    var key = attribute.Name.LocalName;
                    var value = attribute.Value.Trim();
                    if (value.StartsWith('{')) continue; // bindings and resource references are not literal styles
                    if (ColorAttributes.Contains(key) && Color.IsMatch(value)) xamlHints.Add(("XAML_COLOR", site + " " + key));
                    if (TextAttributes.Contains(key) && (value.Contains('你') || value.Contains('您') || value.Contains('！') || value.Contains('!')))
                        xamlHints.Add(("XAML_COPY", site + " " + key));
                    if (key is "Margin" or "Padding" or "Spacing" && value.Split(',').Any(part =>
                            int.TryParse(part.Trim(), out var pixels) && !CommonSpacing.Contains(pixels)))
                        xamlHints.Add(("XAML_SPACING", site + " " + key));
                }
                if (element.Name.LocalName == "Border" && element.Attribute("Style") is null
                    && element.Elements().Any(e => e.Name.LocalName == "StackPanel" && e.Descendants().Any(d => d.Name.LocalName == "ToggleSwitch")))
                    xamlHints.Add(("XAML_CARD", site + " Border/StackPanel/ToggleSwitch"));
            }
        }
        catch (XmlException ex) { xamlHints.Add(("XAML_PARSE", path + ":" + ex.LineNumber)); }
    }

    internal string Snapshot() => JsonSerializer.Serialize(new GovernanceBaseline
    {
        Version = 1,
        FileLines = new SortedDictionary<string, int>(lines.Where(x => x.Value > FileLimit).ToDictionary(), StringComparer.Ordinal),
        EmptyCatches = emptyCatches,
        BoundaryImports = boundaryImports.ToArray(),
    }, new JsonSerializerOptions { WriteIndented = true });

    private static GovernanceBaseline? LoadBaseline(string path)
    {
        GovernanceBaseline? baseline;
        try { baseline = JsonSerializer.Deserialize<GovernanceBaseline>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine("GOVERNANCE_BASELINE missing or unreadable: " + ex.Message);
            return null;
        }
        if (baseline is null || baseline.Version != 1 || baseline.FileLines is null || baseline.EmptyCatches is null || baseline.BoundaryImports is null
            || baseline.FileLines.Any(x => x.Value <= FileLimit) || baseline.EmptyCatches.Any(x => x.Value <= 0))
        {
            Console.Error.WriteLine("GOVERNANCE_BASELINE invalid schema or limits");
            return null;
        }
        return baseline;
    }

    internal static int CompareBaseline(string previousPath)
    {
        var previous = LoadBaseline(previousPath);
        var current = LoadBaseline(BaselinePath);
        if (previous is null || current is null) return 1;
        int errors = 0;
        foreach (var (path, count) in current.FileLines)
        {
            int limit = previous.FileLines.GetValueOrDefault(path, FileLimit);
            if (count <= limit) continue;
            Console.Error.WriteLine($"BASELINE GROWTH LINES {path}: {count} > {limit}"); errors++;
        }
        foreach (var (path, count) in current.EmptyCatches)
        {
            int limit = previous.EmptyCatches.GetValueOrDefault(path);
            if (count <= limit) continue;
            Console.Error.WriteLine($"BASELINE GROWTH EMPTY_CATCH {path}: {count} > {limit}"); errors++;
        }
        var previousImports = previous.BoundaryImports.ToHashSet(StringComparer.Ordinal);
        foreach (var item in current.BoundaryImports.Distinct(StringComparer.Ordinal))
        {
            if (previousImports.Contains(item)) continue;
            Console.Error.WriteLine("BASELINE GROWTH BOUNDARY " + item); errors++;
        }
        if (errors == 0) Console.WriteLine("GOVERNANCE baseline did not grow");
        return errors == 0 ? 0 : 1;
    }

    internal int Check()
    {
        var baseline = LoadBaseline(BaselinePath);
        if (baseline is null) return 1;
        int errors = 0;
        foreach (var (path, count) in lines)
        {
            int allowed = baseline.FileLines.GetValueOrDefault(path, FileLimit);
            if (count <= allowed) continue;
            Console.Error.WriteLine($"BUDGET LINES {path}: {count} > {allowed}"); errors++;
        }
        foreach (var (path, count) in emptyCatches)
        {
            int allowed = baseline.EmptyCatches.GetValueOrDefault(path);
            if (count <= allowed) continue;
            Console.Error.WriteLine($"BUDGET EMPTY_CATCH {path}: {count} > {allowed}"); errors++;
        }
        var knownImports = baseline.BoundaryImports.ToHashSet(StringComparer.Ordinal);
        foreach (var item in boundaryImports)
        {
            if (knownImports.Contains(item)) continue;
            Console.Error.WriteLine("BUDGET BOUNDARY " + item); errors++;
        }
        int reducible = baseline.FileLines.Count(x => lines.GetValueOrDefault(x.Key) < x.Value)
            + baseline.EmptyCatches.Count(x => emptyCatches.GetValueOrDefault(x.Key) < x.Value)
            + knownImports.Count(x => !boundaryImports.Contains(x));
        Console.WriteLine($"GOVERNANCE errors={errors} oversized_files={lines.Count(x => x.Value > FileLimit)} empty_catches={emptyCatches.Values.Sum()} boundary_imports={boundaryImports.Count} reducible_allowances={reducible}");
        return errors;
    }

    internal void Report()
    {
        Console.WriteLine($"GOVERNANCE REPORT files={lines.Count} methods={methods.Count} empty_catches={emptyCatches.Values.Sum()} comment_only={commentOnlyCatches} boundary_imports={boundaryImports.Count}");
        foreach (var item in lines.Where(x => x.Value > FileLimit).OrderByDescending(x => x.Value)) Console.WriteLine($"LINES {item.Value} {item.Key}");
        foreach (var item in emptyCatches) Console.WriteLine($"EMPTY_CATCH {item.Value} {item.Key}");
        foreach (var item in boundaryImports) Console.WriteLine("BOUNDARY " + item);
        var flagged = methods.Where(m => m.Lines > 80 || m.Parameters > 8 || m.Nesting > 5 || m.Complexity > 15).ToList();
        Console.WriteLine($"METHOD advisory={flagged.Count} (lines>80, params>8, nesting>5, decision-score>15)");
        foreach (var item in flagged.OrderByDescending(m => m.Complexity).ThenByDescending(m => m.Lines))
            Console.WriteLine($"METHOD lines={item.Lines} params={item.Parameters} nesting={item.Nesting} decision={item.Complexity} {item.Site}");
        foreach (var group in xamlHints.GroupBy(m => m.Kind))
        {
            Console.WriteLine($"{group.Key} advisory={group.Count()}");
            foreach (var hint in group) Console.WriteLine("  " + hint.Site);
        }
    }

    private sealed record MethodMetric(string Site, int Lines, int Parameters, int Nesting, int Complexity);
    private sealed class GovernanceBaseline
    {
        public int Version { get; set; }
        public SortedDictionary<string, int> FileLines { get; set; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> EmptyCatches { get; set; } = new(StringComparer.Ordinal);
        public string[] BoundaryImports { get; set; } = [];
    }
}
