using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

if (!File.Exists("ClassSoftwareHub.Desktop.csproj")) throw new Exception("Run from the desktop repository root.");
var files = ProductFiles(".")
    .Select(p => Path.GetRelativePath(".", p).Replace('\\','/'))
    .Order(StringComparer.Ordinal).ToArray();
var map = args.Contains("--write-map") || args.Contains("--check-map") ? new ModuleMap() : null;
var bodies = new List<(string key, int count, string site)>();
var names = new Dictionary<string,int>();
var candidates = new List<(string name,string site)>();
var sizes = new List<(int lines,string file)>();
int errors = 0, xaml = 0;
foreach (var path in files)
{
    if (path.EndsWith(".xaml"))
    {
        xaml++;
        foreach (Match m in Regex.Matches(File.ReadAllText(path), @"\w+"))
            names[m.Value] = names.GetValueOrDefault(m.Value) + 1;
    }
    if (!path.EndsWith(".cs")) continue;
    var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.Preview), path);
    sizes.Add((tree.GetText().Lines.Count, path));
    foreach (var d in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
    {
        Console.WriteLine(d);
        errors++;
    }
    var root = tree.GetRoot();
    map?.Record(path, root);
    foreach (var t in root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
        names[t.ValueText] = names.GetValueOrDefault(t.ValueText) + 1;
    foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
    {
        var name = m.Identifier.ValueText;
        var site = $"{path}:{m.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {name}";
        if (m.Modifiers.Any(SyntaxKind.PrivateKeyword) && !m.Modifiers.Any(SyntaxKind.ExternKeyword))
            candidates.Add((name, site));
        SyntaxNode? body = m.Body ?? (SyntaxNode?)m.ExpressionBody;
        if (body == null) continue;
        var tokens = body.DescendantTokens().Select(t => t.Text).ToArray();
        if (tokens.Length >= 40) bodies.Add((string.Join('\u001f', tokens),tokens.Length,site));
    }
}
if (map != null && errors == 0) errors += map.Generate(files, args.Contains("--write-map"));
var clones = bodies.GroupBy(b => b.key).Where(g => g.Count() > 1).OrderByDescending(g => g.First().count).ToList();
var singles = candidates.Where(c => names.GetValueOrDefault(c.name) == 1).ToList();
Console.WriteLine($"CS={sizes.Count} XAML={xaml} ERRORS={errors} DUP_GROUPS={clones.Count} PRIVATE_SINGLE={singles.Count}");
foreach (var s in sizes.OrderByDescending(s => s.lines).Take(args.Contains("--check") ? 5 : int.MaxValue)) Console.WriteLine($"SIZE {s.lines} {s.file}");
foreach (var g in clones) Console.WriteLine($"DUP {g.First().count} {string.Join(" | ",g.Select(b => b.site))}");
foreach (var c in singles) Console.WriteLine($"REVIEW {c.site}");
// 例外以相对路径和方法名标识，行号变化不产生噪音。只提示候选，不自动删代码。
if (args.Contains("--check"))
{
    var reviewed = File.ReadAllLines("tools/source-audit/reviewed.txt").ToHashSet(StringComparer.Ordinal);
    string Key(string site) => Regex.Replace(site, @":\d+ ", " ");
    var findings = clones.Select(g => "DUP " + string.Join(" | ", g.Select(b => Key(b.site))))
        .Concat(singles.Select(c => "REVIEW " + Key(c.site)));
    foreach (var item in findings.Distinct(StringComparer.Ordinal))
    {
        if (reviewed.Remove(item)) continue;
        Console.Error.WriteLine("Needs review: " + item);
        errors++;
    }
    foreach (var item in reviewed.Order(StringComparer.Ordinal))
    {
        Console.Error.WriteLine("Remove stale review: " + item);
        errors++;
    }
}
return errors != 0 ? 1 : 0;

static IEnumerable<string> ProductFiles(string root)
{
    var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    foreach (var file in Directory.EnumerateFiles(root, "*", options))
        if (Path.GetExtension(file) is ".cs" or ".xaml") yield return file;
    foreach (var dir in Directory.EnumerateDirectories(root, "*", options))
    {
        if (Path.GetFileName(dir) is ".git" or "bin" or "obj" or "tools" or "dist" or "node_modules") continue;
        foreach (var file in ProductFiles(dir)) yield return file;
    }
}
