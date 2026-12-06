using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Core.Dictionary;

namespace ClassSoftwareHub.Desktop.Services.Dictionary;

/// <summary>
/// 在线词源。两个接口，按可靠程度排队：先有道（有中文释义），再 Free Dictionary（只有英文释义）。
///
/// <para>
/// <b>为什么不接官方 API。</b>有道开放平台要注册、要密钥、有配额；这里只是查一个词，
/// 走的是它们词典网页自己用的那个查询接口（<c>dict.youdao.com/jsonapi</c>），返回的是完整 JSON，
/// 不解析 HTML、不依赖页面结构。代价是它没有承诺 —— 哪天改了字段名，这边会查不到词，
/// 所以下面每一层解析都做空值保护，任何一处对不上就整体判为"这个源没结果"，交给下一个源。
/// </para>
/// <para>
/// ⚠️ 2026-11-01 实测两个接口在本机都直连可用（有道 ~55 KB、Free Dictionary ~2 KB）。
///    日后若某个源长期不可用，把它的方法摘掉即可，调度层不用改。
/// </para>
/// </summary>
public static class OnlineDictionary
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    private const string YoudaoUrl = "https://dict.youdao.com/jsonapi?q=";
    private const string FreeUrl = "https://api.dictionaryapi.dev/api/v2/entries/en/";

    /// <summary>
    /// 联网查一个词。查询串里有汉字就走中译英，否则走英译中（见 <see cref="LexiconFormat.HasChinese"/>）。
    /// 两个源都没结果时 <see cref="DictResult.Found"/> 为 false；
    /// 连不上或接口出错时 <see cref="DictResult.Error"/> 有值，界面据此提示"网络"而不是"没这个词"。
    /// </summary>
    public static Task<DictResult> LookupAsync(string word) =>
        LexiconFormat.HasChinese(word) ? LookupChineseAsync(word) : LookupEnglishAsync(word);

    /// <summary>英译中：有道优先，Free Dictionary 兜底。</summary>
    private static async Task<DictResult> LookupEnglishAsync(string word)
    {
        var note = "";

        // ① 有道：有中文释义
        try
        {
            var entry = await QueryYoudaoAsync(word);
            if (entry is { IsEmpty: false }) return new DictResult { Entry = entry };
            note = "有道词典未收录该词";
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict", $"有道查询失败：{ex.Message}");
            note = "有道词典暂时连不上";
        }

        // ② Free Dictionary：几乎只有英文释义，作为兜底
        try
        {
            var entry = await QueryFreeAsync(word);
            if (entry is { IsEmpty: false })
                return new DictResult { Entry = entry, Note = note.Length > 0 ? note + "，已改用英文词典" : "" };
            note = note.Length > 0 ? note + "；英文词典也未收录" : "英文词典未收录该词";
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict", $"Free Dictionary 查询失败：{ex.Message}");
            note = note.Length > 0 ? note + "；英文词典也连不上" : "英文词典暂时连不上";
        }

        return new DictResult { Note = note, Error = note };
    }

    /// <summary>
    /// 中译英：有道的「中英」词典（<c>ce</c> 节点）。
    ///
    /// <para>
    /// ⚠️ 这个节点里的英文词藏在 <c>trs[].tr[].l.i</c> 里，而且 <c>i</c> 既可能是纯字符串，
    ///    也可能是 <c>{"#text":"apple","@action":"link"}</c> 这种对象 —— 两个形态都得认，
    ///    否则一半词条只能拿到中文解释、拿不到英文词。
    /// </para>
    /// </summary>
    private static async Task<DictResult> LookupChineseAsync(string word)
    {
        string note;

        try
        {
            var entry = await QueryYoudaoChineseAsync(word);
            if (entry is { IsEmpty: false }) return new DictResult { Entry = entry };
            note = "没有查到这个词的英文译法";
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict", $"中译英查询失败：{ex.Message}");
            note = "词典服务暂时连不上";
        }

        return new DictResult { Note = note, Error = note };
    }

    private static async Task<DictEntry?> QueryYoudaoChineseAsync(string word)
    {
        var json = await Http.GetStringAsync(YoudaoUrl + Uri.EscapeDataString(word));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var words = new List<string>();

        // ① 词典正文：ce.word[].trs[].tr[].l.i[]
        if (root.TryGetProperty("ce", out var ce)
            && ce.TryGetProperty("word", out var ceWords)
            && ceWords.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in ceWords.EnumerateArray())
            {
                if (!w.TryGetProperty("trs", out var trs) || trs.ValueKind != JsonValueKind.Array) continue;

                foreach (var trsItem in trs.EnumerateArray())
                {
                    if (!trsItem.TryGetProperty("tr", out var trList) || trList.ValueKind != JsonValueKind.Array) continue;

                    foreach (var tr in trList.EnumerateArray())
                    {
                        if (!tr.TryGetProperty("l", out var l)) continue;
                        if (!l.TryGetProperty("i", out var items) || items.ValueKind != JsonValueKind.Array) continue;

                        foreach (var item in items.EnumerateArray())
                        {
                            var text = item.ValueKind switch
                            {
                                JsonValueKind.String => item.GetString(),
                                JsonValueKind.Object when item.TryGetProperty("#text", out var t) => t.GetString(),
                                _ => null
                            };

                            if (string.IsNullOrWhiteSpace(text)) continue;
                            text = text!.Trim();

                            // 只收英文词，中文解释（#tran 里那种）不要 —— 那是给人看的，不是译词
                            if (!ContainsAsciiLetter(text)) continue;
                            if (words.Contains(text, StringComparer.OrdinalIgnoreCase)) continue;

                            words.Add(text);
                            if (words.Count >= 8) break;
                        }
                    }
                }
            }
        }

        // ② 网络释义补台：词典没收的词（新词、专名）常常只有这一层
        if (words.Count < 3 && root.TryGetProperty("web_trans", out var web)
            && web.TryGetProperty("web-translation", out var webList)
            && webList.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in webList.EnumerateArray())
            {
                if (!item.TryGetProperty("trans", out var trans) || trans.ValueKind != JsonValueKind.Array) continue;

                var taken = 0;
                foreach (var t in trans.EnumerateArray())
                {
                    if (taken >= 2 || words.Count >= 8) break;
                    if (!t.TryGetProperty("value", out var v)) continue;

                    var text = v.GetString();
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    text = text!.Trim();
                    if (!ContainsAsciiLetter(text)) continue;
                    if (words.Contains(text, StringComparer.OrdinalIgnoreCase)) continue;

                    words.Add(text);
                    taken++;
                }
            }
        }

        if (words.Count == 0) return null;

        var senses = new List<DictSense>(words.Count);
        foreach (var w in words) senses.Add(new DictSense { Text = w });

        return new DictEntry
        {
            Word = word,
            Source = DictSources.Youdao,
            Direction = DictDirections.ZhToEn,
            Senses = senses
        };
    }

    private static bool ContainsAsciiLetter(string text)
    {
        foreach (var c in text)
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z') return true;

        return false;
    }

    // ─────────────────────────── 有道 ───────────────────────────

    private static async Task<DictEntry?> QueryYoudaoAsync(string word)
    {
        var json = await Http.GetStringAsync(YoudaoUrl + Uri.EscapeDataString(word));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var phonetic = "";
        var senses = new List<DictSense>();

        // 词形变化挂在 ec.word[0] 上，块外还要用，所以在这里留一份引用。
        JsonElement? ecWord = null;

        // ① 英汉词条：ec.word[0] 下面 trs[] → tr[] → l.i[] 是一串 "词性. 释义"
        if (root.TryGetProperty("ec", out var ec)
            && ec.TryGetProperty("word", out var ecWords)
            && ecWords.ValueKind == JsonValueKind.Array
            && ecWords.GetArrayLength() > 0)
        {
            var w = ecWords[0];
            ecWord = w;

            try
            {
                // 美音优先：教室场景念出来的多半是美音
                if (w.TryGetProperty("usphone", out var us) && us.GetString() is { Length: > 0 } usText)
                    phonetic = usText;
                else if (w.TryGetProperty("ukphone", out var uk) && uk.GetString() is { Length: > 0 } ukText)
                    phonetic = ukText;
            }
            catch
            {
                // 音标字段缺失不影响查词
            }

            try
            {
                if (w.TryGetProperty("trs", out var trs) && trs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var trsItem in trs.EnumerateArray())
                    {
                        if (!trsItem.TryGetProperty("tr", out var trList) || trList.ValueKind != JsonValueKind.Array) continue;

                        foreach (var tr in trList.EnumerateArray())
                        {
                            if (!tr.TryGetProperty("l", out var l)) continue;
                            if (!l.TryGetProperty("i", out var items) || items.ValueKind != JsonValueKind.Array) continue;

                            foreach (var item in items.EnumerateArray())
                            {
                                var text = item.GetString();
                                if (string.IsNullOrWhiteSpace(text)) continue;
                                senses.Add(LexiconFormat.SplitPos(text));
                            }
                        }
                    }
                }
            }
            catch
            {
                // 释义结构对不上就当这个词没有中文释义
            }
        }

        // ② 简单词条（短语、专名常常只有这一层）：音标在这儿
        if (phonetic.Length == 0
            && root.TryGetProperty("simple", out var simple)
            && simple.TryGetProperty("word", out var simpleWords)
            && simpleWords.ValueKind == JsonValueKind.Array
            && simpleWords.GetArrayLength() > 0)
        {
            var w = simpleWords[0];
            try
            {
                if (w.TryGetProperty("usphone", out var us) && us.GetString() is { Length: > 0 } usText) phonetic = usText;
                else if (w.TryGetProperty("ukphone", out var uk) && uk.GetString() is { Length: > 0 } ukText) phonetic = ukText;
            }
            catch
            {
                // 同上
            }
        }

        if (senses.Count == 0) return null;

        var examples = ReadYoudaoSentences(root);

        return new DictEntry
        {
            Word = word,
            Phonetic = phonetic.Length > 0 ? "/" + phonetic.Trim('/') + "/" : "",
            Source = DictSources.Youdao,
            Senses = senses,
            Examples = examples,
            Forms = ReadYoudaoForms(ecWord),
            Derivatives = ReadYoudaoDerivatives(root),
            Phrases = ReadYoudaoPhrases(root),
        };
    }

    /// <summary>
    /// 词形变化：<c>ec.word[0].wfs[]</c> → <c>{ wf: { name: "过去式", value: "ran" } }</c>（2026-12-06）。
    /// 名字是中文，直接用；超过 8 条就截断（一般就 5 条）。
    /// </summary>
    private static List<DictForm> ReadYoudaoForms(JsonElement? ecWord)
    {
        var list = new List<DictForm>();
        if (ecWord is not { } w) return list;

        try
        {
            if (!w.TryGetProperty("wfs", out var wfs) || wfs.ValueKind != JsonValueKind.Array) return list;

            foreach (var item in wfs.EnumerateArray())
            {
                if (!item.TryGetProperty("wf", out var wf) || wf.ValueKind != JsonValueKind.Object) continue;

                var name = GetStr(wf, "name");
                var value = GetStr(wf, "value");
                if (name.Length == 0 || value.Length == 0) continue;
                if (list.Any(f => f.Value == value)) continue;      // 复数与第三人称单数常常同为 runs

                list.Add(new DictForm { Name = name, Value = value });
                if (list.Count >= 8) break;
            }
        }
        catch
        {
            // 词形是锦上添花，结构对不上就算了
        }

        return list;
    }

    /// <summary>
    /// 派生词：<c>rel_word.rels[]</c> → <c>{ rel: { pos: "n.", words: [{ word, tran }] } }</c>（2026-12-06）。
    /// 按词性分组给出，同一词性下可能好几个（running / runner）；同一单词只保留一次。
    /// </summary>
    private static List<DictDerivative> ReadYoudaoDerivatives(JsonElement root)
    {
        var list = new List<DictDerivative>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (!root.TryGetProperty("rel_word", out var rel) || rel.ValueKind != JsonValueKind.Object) return list;

            // 老接口是 rels[]，个别词直接给 rels 对象；两种都试
            if (!rel.TryGetProperty("rels", out var rels)) return list;

            IEnumerable<JsonElement> items = rels.ValueKind == JsonValueKind.Array
                ? rels.EnumerateArray()
                : rels.ValueKind == JsonValueKind.Object ? new[] { rels } : Array.Empty<JsonElement>();

            foreach (var item in items)
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (!item.TryGetProperty("rel", out var one) || one.ValueKind != JsonValueKind.Object) continue;

                var pos = GetStr(one, "pos");
                if (!one.TryGetProperty("words", out var words) || words.ValueKind != JsonValueKind.Array) continue;

                foreach (var w in words.EnumerateArray())
                {
                    if (w.ValueKind != JsonValueKind.Object) continue;

                    var word = GetStr(w, "word");
                    if (word.Length == 0 || !seen.Add(word)) continue;

                    list.Add(new DictDerivative
                    {
                        Pos = pos,
                        Word = word,
                        Meaning = GetStr(w, "tran").Trim(),
                    });

                    if (list.Count >= 12) return list;
                }
            }
        }
        catch
        {
            // 同上，取不到就不显示这一块
        }

        return list;
    }

    /// <summary>
    /// 短语搭配：<c>phrs.phrs[]</c> → <c>{ phr: { headword: { l: { i } }, trs[] } }</c>（2026-12-06）。
    /// 只有英文短语 + 中文意思，正好塞进 <see cref="DictExample"/>。
    /// </summary>
    private static List<DictExample> ReadYoudaoPhrases(JsonElement root)
    {
        var list = new List<DictExample>();

        try
        {
            if (!root.TryGetProperty("phrs", out var phrs) || phrs.ValueKind != JsonValueKind.Object) return list;
            if (!phrs.TryGetProperty("phrs", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;

            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (!item.TryGetProperty("phr", out var phr) || phr.ValueKind != JsonValueKind.Object) continue;

                var head = "";
                if (phr.TryGetProperty("headword", out var hw)
                    && hw.TryGetProperty("l", out var hl)
                    && hl.TryGetProperty("i", out var hi))
                {
                    head = hi.ValueKind == JsonValueKind.String ? hi.GetString() ?? "" : "";
                }

                if (head.Length == 0) continue;

                var meaning = "";
                if (phr.TryGetProperty("trs", out var trs) && trs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tr in trs.EnumerateArray())
                    {
                        if (!tr.TryGetProperty("tr", out var t1)) continue;
                        if (!t1.TryGetProperty("l", out var l)) continue;
                        if (!l.TryGetProperty("i", out var i)) continue;
                        if (i.ValueKind == JsonValueKind.String) { meaning = i.GetString() ?? ""; break; }
                    }
                }

                if (meaning.Length == 0) continue;

                list.Add(new DictExample { En = head, Zh = meaning.Trim() });
                if (list.Count >= 8) break;
            }
        }
        catch
        {
            // 短语是附加信息
        }

        return list;
    }

    /// <summary>从 JSON 对象里读一个字符串字段，缺失或类型不对都返回空串。</summary>
    private static string GetStr(JsonElement obj, string name)
    {
        try
        {
            return obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? ""
                : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>双语例句：sentence（原文）+ sentence-translation（译文）。最多取五条。</summary>
    private static List<DictExample> ReadYoudaoSentences(JsonElement root)
    {
        var list = new List<DictExample>();
        try
        {
            if (!root.TryGetProperty("blng_sents_part", out var part)) return list;
            if (!part.TryGetProperty("sentence-pair", out var pairs) || pairs.ValueKind != JsonValueKind.Array) return list;

            foreach (var pair in pairs.EnumerateArray())
            {
                if (list.Count >= 5) break;

                var en = pair.TryGetProperty("sentence", out var s) ? s.GetString() : null;
                var zh = pair.TryGetProperty("sentence-translation", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(en)) continue;

                list.Add(new DictExample
                {
                    En = StripTags(en!).Trim(),
                    Zh = StripTags(zh ?? "").Trim()
                });
            }
        }
        catch
        {
            // 例句是锦上添花，取不到就算了
        }

        return list;
    }

    /// <summary>例句里带 <c>&lt;b&gt;…&lt;/b&gt;</c> 高亮标记，界面上不显示标签，直接抹掉。</summary>
    private static string StripTags(string text) => text.Replace("<b>", "", StringComparison.OrdinalIgnoreCase)
                                                        .Replace("</b>", "", StringComparison.OrdinalIgnoreCase);

    // ────────────────────── Free Dictionary ──────────────────────

    private static async Task<DictEntry?> QueryFreeAsync(string word)
    {
        var json = await Http.GetStringAsync(FreeUrl + Uri.EscapeDataString(word));
        using var doc = JsonDocument.Parse(json);

        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;

        var first = doc.RootElement[0];
        var phonetic = "";
        var senses = new List<DictSense>();

        try
        {
            if (first.TryGetProperty("phonetic", out var ph) && ph.GetString() is { Length: > 0 } phText)
            {
                phonetic = phText;
            }
            else if (first.TryGetProperty("phonetics", out var phonetics) && phonetics.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in phonetics.EnumerateArray())
                {
                    if (p.TryGetProperty("text", out var t) && t.GetString() is { Length: > 0 } text)
                    {
                        phonetic = text;
                        break;
                    }
                }
            }
        }
        catch
        {
            // 音标取不到不影响释义
        }

        try
        {
            if (first.TryGetProperty("meanings", out var meanings) && meanings.ValueKind == JsonValueKind.Array)
            {
                foreach (var meaning in meanings.EnumerateArray())
                {
                    var pos = meaning.TryGetProperty("partOfSpeech", out var p) ? p.GetString() ?? "" : "";
                    if (!meaning.TryGetProperty("definitions", out var defs) || defs.ValueKind != JsonValueKind.Array) continue;

                    var taken = 0;
                    foreach (var def in defs.EnumerateArray())
                    {
                        if (taken >= 3) break;
                        var text = def.TryGetProperty("definition", out var d) ? d.GetString() : null;
                        if (string.IsNullOrWhiteSpace(text)) continue;

                        senses.Add(new DictSense { Pos = pos.Length > 0 ? pos + "." : "", Text = text!.Trim() });
                        taken++;
                    }
                }
            }
        }
        catch
        {
            // 同上
        }

        if (senses.Count == 0) return null;

        return new DictEntry
        {
            Word = word,
            Phonetic = phonetic.Length > 0 ? "/" + phonetic.Trim('/') + "/" : "",
            Source = DictSources.FreeDictionary,
            Senses = senses
        };
    }
}
