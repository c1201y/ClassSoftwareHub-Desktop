using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Core.Dictionary;

internal static class LookupRules
{
    // 与两个入口的类型选择顺序一致。异步结果及取消仍由各自窗口管理。
    internal static Task Submit(int mode, string? query, Func<string,string,Task> search,
        Func<string,Task> chinese, Func<string,Task> translate)
    {
        var text = (query ?? "").Trim();
        if (text.Length == 0) return Task.CompletedTask;
        return mode switch
        {
            1 or 2 => search(text, QueryModes.Word),
            3 => chinese(text),
            4 or 5 => translate(text),
            _ when LexiconFormat.HasChinese(text) && !QueryModes.LooksLikeSentence(text) => chinese(text),
            _ => search(text, QueryModes.Auto)
        };
    }

    // 保持旧存档的两个并行列表及十条上限。旧版本可能没有时间列。
    internal static void Record(List<string> words, List<string> times, string word, DateTimeOffset now)
    {
        if (word.Length == 0) return;
        const int limit = 10;
        var stamp = now.ToString("O");
        if (times.Count > words.Count) times.RemoveRange(words.Count, times.Count - words.Count);
        while (times.Count < words.Count) times.Add(stamp);
        var index = words.FindIndex(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            words.RemoveAt(index);
            times.RemoveAt(index);
        }
        words.Insert(0, word);
        times.Insert(0, stamp);
        if (words.Count > limit) words.RemoveRange(limit, words.Count - limit);
        if (times.Count > limit) times.RemoveRange(limit, times.Count - limit);
    }

    /// <summary>教案纯文本顺序固定为单词、音标、释义、词形、派生词、短语及例句。</summary>
    internal static string BuildCopyText(DictEntry? entry)
    {
        if (entry is null) return "";

        var sb = new StringBuilder();
        sb.Append(entry.Word);
        if (entry.Phonetic.Length > 0) sb.Append(' ').Append(entry.Phonetic);
        sb.AppendLine();

        foreach (var sense in entry.Senses)
        {
            if (sense.Pos.Length > 0) sb.Append(sense.Pos).Append(' ');
            sb.AppendLine(sense.Text);
        }

        if (entry.Forms.Count > 0)
        {
            sb.AppendLine();
            foreach (var f in entry.Forms) sb.AppendLine(f.Name + "：" + f.Value);
        }

        if (entry.Derivatives.Count > 0)
        {
            sb.AppendLine().AppendLine("派生词");
            foreach (var d in entry.Derivatives)
            {
                if (d.Pos.Length > 0) sb.Append(d.Pos).Append(' ');
                sb.Append(d.Word);
                if (d.Meaning.Length > 0) sb.Append(' ').Append(d.Meaning);
                sb.AppendLine();
            }
        }

        if (entry.Phrases.Count > 0)
        {
            sb.AppendLine().AppendLine("短语");
            foreach (var p in entry.Phrases) sb.AppendLine(p.En + "  " + p.Zh);
        }

        foreach (var example in entry.Examples)
        {
            sb.AppendLine().AppendLine(example.En);
            if (example.Zh.Length > 0) sb.AppendLine(example.Zh);
        }

        return sb.ToString().TrimEnd();
    }
}
