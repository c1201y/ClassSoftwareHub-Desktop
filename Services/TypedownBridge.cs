using System;
using System.Collections.Generic;
using System.Text.Json;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.Web.WebView2.Core;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// Typedown 编辑器前端与 WinUI 宿主之间的桥（2026-12-05）。
///
/// <para>
/// 协议抄自前端 <c>services/transport.ts</c>，只有三种包：
/// <list type="bullet">
///   <item><c>invoke</c>：前端请宿主办事，带 id。宿主回包是 <c>{ name: id, args: { code, data } }</c>，
///         前端拿 <c>code == 0</c> 当成功、其余当失败。</item>
///   <item><c>diffmsg</c>：只发变更片段。正文按「旧 JSON 串的 [start,end) 换成 args」重组。</item>
///   <item><c>message</c>：单向通知，宿主不回。</item>
/// </list>
/// </para>
///
/// <para>
/// ⛔ <b>diff 包里的 args 不是完整 JSON</b>：它是在 <c>JSON.stringify({text})</c> 的结果上切出来的中间段，
/// 可能落在字符串中间。所以必须先拼回整串再解析，直接 <c>JsonDocument.Parse(args)</c> 必然失败。
/// 这条搞错的表现是「保存出来的文件少字或者乱码」，而且只在长文档、连续输入时才出现。
/// </para>
///
/// <para>
/// 宿主发给前端一律 <c>PostWebMessageAsString</c>，包体 <c>{ name, args }</c>；
/// 前端能听的消息名以 <c>services/*.ts</c> 里的 <c>addListener</c> 为准，本类只用到
/// <c>SetMarkdown</c> 与 <c>ThemeChanged</c>。
/// </para>
/// </summary>
public sealed class TypedownBridge
{
    private readonly CoreWebView2 _core;
    private readonly Func<bool> _isDark;

    private readonly object _gate = new();

    /// <summary>前端最后一次收到的正文 JSON 串（形如 <c>{"text":"..."}</c>），diff 以它为基准。</summary>
    private string _jsonText = "{\"text\":\"\"}";

    private string _markdown = string.Empty;
    private bool _ready;
    private volatile bool _dirty;

    public TypedownBridge(CoreWebView2 core, Func<bool> isDark)
    {
        _core = core;
        _isDark = isDark;
    }

    /// <summary>正文被改动（每次输入都会触发，节流由调用方决定）。</summary>
    public event Action? TextChanged;

    /// <summary>前端报告自己起来了。首次可能来两次（GetCurrentTheme 后和 contentLoaded），幂等。</summary>
    public event Action? BecameReady;

    /// <summary>前端要把某条 URI 交给系统打开。</summary>
    public event Action<string>? OpenUriRequested;

    /// <summary>网页里按下 Ctrl+S（注入脚本转发过来）。前端不处理保存，保存归宿主。</summary>
    public event Action? SaveRequested;

    /// <summary>向编辑器发命令：SettingsChanged / Search / Find / Replace / Format / SearchOpenChange 等。</summary>
    public void Send(string name, object? body = null) => Post(name, body);

    public string Markdown
    {
        get { lock (_gate) return _markdown; }
    }

    public bool IsReady => _ready;

    /// <summary>是否有过改动（保存后由调用方清掉）。</summary>
    public bool IsDirty => _dirty;

    public void ClearDirty() => _dirty = false;

    // ── 收 ──────────────────────────────────────────────────────

    public void Handle(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw); }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "编辑器消息不是合法 JSON：" + ex.Message);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeEl)) return;

            switch (typeEl.GetString())
            {
                case "invoke": HandleInvoke(root); break;
                case "diffmsg": HandleDiff(root); break;
                case "message": HandleNotify(root); break;
            }
        }
    }

    private void HandleInvoke(JsonElement root)
    {
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        var args = root.TryGetProperty("args", out var argsEl) ? argsEl : default;

        switch (name)
        {
            case "GetSettings":
                // ⛔ 字段名必须全小写：它自家宿主用 Newtonsoft 的 CamelCaseNamingStrategy 发这些字段，
                //    前端按 markdown / fontSize / editorAreaWidth 这些小写名解构。写成 PascalCase 编辑器就是空白一片。
                Reply(id, new
                {
                    focusMode = false,
                    typewriter = false,
                    sourceCode = false,
                    fontSize = 16,
                    lineHeight = 1.75,
                    autoPairBracket = true,
                    autoPairQuote = true,
                    trimUnnecessaryCodeBlockEmptyLines = false,
                    preferLooseListItem = true,
                    autoPairMarkdownSyntax = true,
                    editorAreaWidth = 760,
                    tabSize = 4,
                    markdown = Markdown,
                    basePath = (string?)null,
                });
                break;

            case "GetCurrentTheme":
                Reply(id, ThemePayload());
                break;

            case "GetStringResources":
                Reply(id, new Dictionary<string, string>
                {
                    ["InputFootnoteDefine"] = "在此输入脚注定义",
                    ["InputYAMLFrontMatter"] = "在此输入 YAML 元信息",
                    ["InputMathFormula"] = "在此输入数学公式",
                    ["InputLanguageIdentifier"] = "在此输入语言标识",
                    ["ClickToAddAnImage"] = "点击添加图片",
                    ["LoadImageFail"] = "图片加载失败",
                    ["Footnote"] = "脚注",
                });
                break;

            case "LoadImage":
                Reply(id, new
                {
                    url = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("url", out var u)
                        ? u.GetString()
                        : null,
                });
                break;

            case "ResizeTable":
                Reply(id, new
                {
                    row = ReadInt(args, "row", 1),
                    column = ReadInt(args, "column", 1),
                });
                break;

            case "SetClipboard":
                Reply(id, TrySetClipboard(args));
                break;

            case "OpenNewWindow":
                if (args.ValueKind == JsonValueKind.String)
                {
                    var uri = args.GetString();
                    if (!string.IsNullOrWhiteSpace(uri)) OpenUriRequested?.Invoke(uri!);
                }
                Reply(id, null);
                break;

            case "ContentLoaded":
                if (!_ready)
                {
                    _ready = true;
                    BecameReady?.Invoke();
                }
                Reply(id, null);
                break;

            case "UnhandledException":
                AppLog.Warn("markdown", "编辑器内部异常：" + args.ToString());
                Reply(id, null);
                break;

            default:
                // ExportCallback / PrintHTML 等：导出由宿主的 MarkdownExport 直接做，前端这条线不回。
                Reply(id, null);
                break;
        }
    }

    private void HandleDiff(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
        if (!string.Equals(name, "MarkdownChange", StringComparison.Ordinal)) return;

        var argsStr = root.TryGetProperty("args", out var argsEl) ? argsEl.GetString() ?? "" : "";
        var isDiff = root.TryGetProperty("diff", out var diffEl) && diffEl.GetBoolean();

        var changed = false;
        lock (_gate)
        {
            if (!isDiff)
            {
                _jsonText = argsStr;
            }
            else
            {
                var start = ReadInt(root, "start", 0);
                var end = ReadInt(root, "end", 0);

                if (start >= 0 && end >= start && end <= _jsonText.Length && start <= _jsonText.Length)
                {
                    _jsonText = string.Concat(_jsonText.AsSpan(0, start), argsStr, _jsonText.AsSpan(end));
                }
                else
                {
                    // 基准对不上（理论不该发生）：丢掉这段 diff，宁可少一次同步也不要拼出乱码。
                    AppLog.Warn("markdown", $"diff 区间越界（{start},{end} / {_jsonText.Length}），已忽略");
                    return;
                }
            }

            try
            {
                using var inner = JsonDocument.Parse(_jsonText);
                var text = inner.RootElement.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                if (!string.Equals(text, _markdown, StringComparison.Ordinal))
                {
                    _markdown = text;
                    changed = true;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("markdown", "正文 JSON 解析失败：" + ex.Message);
                return;
            }
        }

        if (!changed) return;
        _dirty = true;
        TextChanged?.Invoke();
    }

    private void HandleNotify(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;

        if (string.Equals(name, "FileLoaded", StringComparison.Ordinal) && !_ready)
        {
            _ready = true;
            BecameReady?.Invoke();
        }
        else if (string.Equals(name, "SaveRequested", StringComparison.Ordinal))
        {
            SaveRequested?.Invoke();
        }
    }

    // ── 发 ──────────────────────────────────────────────────────

    /// <summary>把一份正文推给编辑器（打开文件、切换草稿都走这条）。</summary>
    public void PushDocument(string text, string? basePath = null)
    {
        lock (_gate)
        {
            _markdown = text;
            _jsonText = JsonSerializer.Serialize(new { text });
        }
        _dirty = false;

        Post("SetMarkdown", new { text, cursor = (string?)null, basePath });
    }

    /// <summary>主题或强调色变了，通知编辑器重挂样式。</summary>
    public void PushTheme() => Post("ThemeChanged", ThemePayload());

    private object ThemePayload()
    {
        var dark = _isDark();

        // ⚠️ 前端对 accentColor 取小写 r/g/b/a、对 background 取大写 R/G/B/A，两套写法不统一。
        //    这里两套键都给，省得猜它到底按哪套读；多两个字段不影响。
        return new
        {
            theme = dark ? "Dark" : "Light",
            accentColor = new Dictionary<string, object>
            {
                ["r"] = dark ? 96 : 0,
                ["g"] = dark ? 172 : 103,
                ["b"] = 210,
                ["a"] = 1,
                ["R"] = dark ? 96 : 0,
                ["G"] = dark ? 172 : 103,
                ["B"] = 210,
                ["A"] = 1,
            },
            background = new Dictionary<string, object>
            {
                ["r"] = dark ? 40 : 255,
                ["g"] = dark ? 40 : 255,
                ["b"] = dark ? 40 : 255,
                ["a"] = 1,
                ["R"] = dark ? 40 : 255,
                ["G"] = dark ? 40 : 255,
                ["B"] = dark ? 40 : 255,
                ["A"] = 1,
            },
        };
    }

    private void Reply(string id, object? data)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { name = id, args = new { code = 0, data } });
            _core.PostWebMessageAsString(json);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "回包失败：" + ex.Message);
        }
    }

    private void Post(string name, object? args)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { name, args });
            _core.PostWebMessageAsString(json);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "推送失败：" + ex.Message);
        }
    }

    private static int ReadInt(JsonElement el, string name, int fallback)
    {
        if (el.ValueKind != JsonValueKind.Object) return fallback;
        if (!el.TryGetProperty(name, out var v)) return fallback;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : fallback;
    }

    private static bool TrySetClipboard(JsonElement args)
    {
        try
        {
            if (args.ValueKind != JsonValueKind.Object) return false;

            var type = args.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (!args.TryGetProperty("data", out var data)) return false;

            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            if (string.Equals(type, "Text", StringComparison.OrdinalIgnoreCase))
            {
                package.SetText(data.ToString());
            }
            else
            {
                package.SetText(data.ToString());
            }

            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "写剪贴板失败：" + ex.Message);
            return false;
        }
    }
}
