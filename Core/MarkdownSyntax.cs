using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Core;

internal static class MarkdownSyntax
{
    internal static int IndentOf(string raw)
    {
        var count = 0;
        foreach (var ch in raw)
        {
            if (ch == ' ') count++;
            else if (ch == '\t') count += 4;
            else break;
        }

        return count;
    }

    internal static List<string> SplitRow(string line)
    {
        var trimmed = line.Trim().Replace('｜', '|');
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];

        var cells = new List<string>();
        foreach (var part in trimmed.Split('|')) cells.Add(part.Trim());
        return cells;
    }

    internal static bool TryOrderedItem(string line, out string marker, out string rest)
    {
        marker = "";
        rest = "";

        var i = 0;
        while (i < line.Length && char.IsDigit(line[i])) i++;

        if (i == 0 || i + 1 >= line.Length) return false;
        if (line[i] != '.' && line[i] != ')') return false;
        if (line[i + 1] != ' ') return false;

        marker = line[..(i + 1)];
        rest = line[(i + 1)..].Trim();
        return true;
    }
}
