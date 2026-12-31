using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

if (!File.Exists("ClassSoftwareHub.Desktop.csproj")) throw new Exception("Run from the desktop repository root.");
var files = Directory.EnumerateFiles(".", "*", SearchOption.AllDirectories)
    .Select(p => Path.GetRelativePath(".", p).Replace('\\','/'))
    .Where(p => !p.Split('/').Any(x => x is ".git" or "bin" or "obj" or "tools" or "dist" or "node_modules"))
    .Order(StringComparer.Ordinal).ToArray();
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
var clones = bodies.GroupBy(b => b.key).Where(g => g.Count() > 1).OrderByDescending(g => g.First().count).ToList();
var singles = candidates.Where(c => names.GetValueOrDefault(c.name) == 1).ToList();
Console.WriteLine($"CS={sizes.Count} XAML={xaml} ERRORS={errors} DUP_GROUPS={clones.Count} PRIVATE_SINGLE={singles.Count}");
foreach (var s in sizes.OrderByDescending(s => s.lines)) Console.WriteLine($"SIZE {s.lines} {s.file}");
foreach (var g in clones) Console.WriteLine($"DUP {g.First().count} {string.Join(" | ",g.Select(b => b.site))}");
foreach (var c in singles) Console.WriteLine($"REVIEW {c.site}");
return errors != 0 ? 1 : 0;
