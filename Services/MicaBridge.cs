using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.Web.WebView2.Core;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>编辑器大纲中的一条标题。</summary>
public sealed record MicaOutlineItem(int Level, string Text);

/// <summary>编辑器上报的字数统计（与前端 <c>editor.stats</c> 对齐）。</summary>
public sealed record MicaStats(
    int Words,
    int Chars,
    int CharsWithSpaces,
    int Han,
    bool HasSelection,
    int SelectedWords,
    int SelectedChars,
    int SelectedCharsWithSpaces,
    int SelectedHan);

/// <summary>
/// 新版 Markdown 编辑器（Mica 前端）与原生宿主之间的桥（2026-12-22）。
///
/// <para>
/// 协议是 JSON-RPC 2.0（<c>web/src/ipc/protocol.ts</c>）：
/// <list type="bullet">
///   <item>宿主 → 前端：通知 <c>{jsonrpc:'2.0', method, params}</c>，或带 <c>id</c> 的请求；
///         前端回 <c>{jsonrpc:'2.0', id, result | error}</c>。</item>
///   <item>前端 → 宿主：同样两种形态。<c>note.save</c> 既可能是通知（自动保存），
///         也可能是请求（用户点保存时 <c>saveNow</c> 发的），都要回包。</item>
/// </list>
/// </para>
///
/// <para>
/// ⛔ 消息一律用 <see cref="CoreWebView2.PostWebMessageAsJson"/> 发；前端按对象读
/// <c>event.data</c>，发字符串会让它整条解析失败。
/// </para>
/// </summary>
public sealed class MicaBridge
{
    private readonly CoreWebView2 _core;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly Dictionary<int, TaskCompletionSource<JsonElement?>> _pending = new();
    private int _nextRequestId;

    /// <summary>前端因输入或加载导致正文变化（<c>note.changed</c>）。参数：relPath、body。</summary>
    public event Action<string, string>? BodyChanged;

    /// <summary>前端上报字数统计。</summary>
    public event Action<MicaStats>? StatsUpdated;

    /// <summary>前端上报大纲标题列表（<c>editor.outline.items</c>）。</summary>
    public event Action<IReadOnlyList<MicaOutlineItem>>? OutlineUpdated;

    /// <summary>前端上报当前所在标题（<c>editor.outline.activeIndex</c>）。</summary>
    public event Action<int>? ActiveHeadingChanged;

    /// <summary>查找命中变化（当前第几项 / 总数）。</summary>
    public event Action<int, int>? SearchStatusChanged;

    /// <summary>缩放比例变化（0.5–3）。</summary>
    public event Action<double>? ZoomChanged;

    /// <summary>加载会话完成（success）。</summary>
    public event Action<string, bool>? LoadFinished;

    /// <summary>编辑器请求用系统浏览器打开 http/https/mailto 链接。</summary>
    public event Action<string>? ExternalUrlRequested;

    /// <summary>编辑器请求打开本地相对链接。</summary>
    public event Action<string>? LocalLinkRequested;

    /// <summary>编辑器转发的宿主级快捷键/菜单动作（save/find/replace/toggleSource 等）。</summary>
    public event Action<string>? ShortcutRequested;

    /// <summary>演示页面已就绪（<c>presentation.ready</c>），可以推送 <c>presentation.load</c>。</summary>
    public event Action? PresentationReady;

    /// <summary>演示页面请求退出（<c>presentation.exit</c>，Esc）。</summary>
    public event Action? PresentationExitRequested;

    /// <summary>演示页面内部错误（<c>presentation.error</c>）。</summary>
    public event Action<string>? PresentationError;

    /// <summary>前端把正文保存到文件：参数 relPath、body。抛异常会作为错误回给前端。</summary>
    public Func<string, string, Task>? SaveNoteRequested { get; set; }

    /// <summary>前端粘贴/拖入图片要求落盘。参数：noteAbsPath、dataBase64、sourcePath、ext、sourceName；返回写入 .md 的 src。</summary>
    public Func<string, string?, string?, string?, string?, Task<string?>>? SaveImageRequested { get; set; }

    public MicaBridge(CoreWebView2 core)
    {
        _core = core;
    }

    // ── 收消息 ─────────────────────────────────────────────────

    public void Handle(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            var hasMethod = root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String;
            int? id = null;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt32(out var parsedId))
                id = parsedId;

            JsonElement? parameters = null;
            if (root.TryGetProperty("params", out var paramsEl))
                parameters = paramsEl.Clone();

            if (hasMethod)
            {
                var method = methodEl.GetString()!;
                if (id is { } requestId)
                {
                    _ = HandleRequestAsync(requestId, method, parameters);
                }
                else
                {
                    _ = HandleNotificationAsync(method, parameters);
                }
            }
            else if (id is { } responseId)
            {
                HandleResponse(responseId, root);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "Mica 消息解析失败：" + ex.Message);
        }
    }

    private async Task HandleRequestAsync(int id, string method, JsonElement? parameters)
    {
        try
        {
            object? result = method switch
            {
                "note.save" => await SaveNoteFromParamsAsync(parameters).ConfigureAwait(false),
                "image.save" => await SaveImageFromParamsAsync(parameters).ConfigureAwait(false),
                "link.title" => new { title = (string?)null },
                "host.editorClipboard" => null,
                _ => throw new NotSupportedException("Method not found: " + method),
            };

            Reply(id, result);
        }
        catch (NotSupportedException ex)
        {
            ReplyError(id, -32601, ex.Message);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", $"Mica 请求 {method} 失败：{ex.Message}");
            ReplyError(id, -32000, ex.Message);
        }
    }

    private async Task HandleNotificationAsync(string method, JsonElement? p)
    {
        try
        {
            switch (method)
            {
                case "note.changed":
                    if (p is { } changed)
                    {
                        var relPath = ReadString(changed, "relPath") ?? "";
                        var body = ReadString(changed, "body");
                        if (body is not null) BodyChanged?.Invoke(relPath, body);
                    }
                    break;

                case "note.save":
                    // 自动保存通知：写盘失败只记日志，不弹错（用户下次手动保存会再报）。
                    try { await SaveNoteFromParamsAsync(p).ConfigureAwait(false); }
                    catch (Exception ex) { AppLog.Warn("markdown", "Mica 自动保存失败：" + ex.Message); }
                    break;

                case "editor.loadFinished":
                    if (p is { } loaded)
                        LoadFinished?.Invoke(ReadString(loaded, "session") ?? "", ReadBool(loaded, "success"));
                    break;

                case "editor.stats":
                    if (p is { } st)
                    {
                        StatsUpdated?.Invoke(new MicaStats(
                            ReadInt(st, "words"),
                            ReadInt(st, "chars"),
                            ReadInt(st, "charsWithSpaces", ReadInt(st, "chars")),
                            ReadInt(st, "han"),
                            ReadBool(st, "hasSelection"),
                            ReadInt(st, "selectedWords"),
                            ReadInt(st, "selectedChars"),
                            ReadInt(st, "selectedCharsWithSpaces"),
                            ReadInt(st, "selectedHan")));
                    }
                    break;

                case "editor.outline":
                    if (p is { } ol)
                    {
                        if (ol.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                        {
                            var items = new List<MicaOutlineItem>();
                            foreach (var item in itemsEl.EnumerateArray())
                            {
                                items.Add(new MicaOutlineItem(
                                    ReadInt(item, "level", 1),
                                    ReadString(item, "text") ?? ""));
                            }
                            OutlineUpdated?.Invoke(items);
                        }
                        if (ol.TryGetProperty("activeIndex", out var activeEl) && activeEl.ValueKind == JsonValueKind.Number
                            && activeEl.TryGetInt32(out var active))
                        {
                            ActiveHeadingChanged?.Invoke(active);
                        }
                    }
                    break;

                case "editor.searchStatus":
                    if (p is { } ss)
                        SearchStatusChanged?.Invoke(ReadInt(ss, "current"), ReadInt(ss, "total"));
                    break;

                case "editor.zoom":
                    if (p is { } zm && zm.TryGetProperty("factor", out var factorEl) && factorEl.ValueKind == JsonValueKind.Number)
                        ZoomChanged?.Invoke(factorEl.GetDouble());
                    break;

                case "host.openExternal":
                    if (p is { } ext && ReadString(ext, "url") is { Length: > 0 } url)
                        ExternalUrlRequested?.Invoke(url);
                    break;

                case "host.openLocalLink":
                    if (p is { } local && ReadString(local, "href") is { Length: > 0 } href)
                        LocalLinkRequested?.Invoke(href);
                    break;

                case "host.shortcut":
                    if (p is { } sc && ReadString(sc, "action") is { Length: > 0 } action)
                        ShortcutRequested?.Invoke(action);
                    break;

                case "presentation.ready":
                    PresentationReady?.Invoke();
                    break;

                case "presentation.exit":
                    PresentationExitRequested?.Invoke();
                    break;

                case "presentation.error":
                    if (p is { } pe && ReadString(pe, "message") is { Length: > 0 } pem)
                        PresentationError?.Invoke(pem);
                    break;

                case "log":
                    if (p is { } lg)
                    {
                        var level = ReadString(lg, "level") ?? "info";
                        var message = ReadString(lg, "message") ?? "";
                        if (string.Equals(level, "error", StringComparison.OrdinalIgnoreCase))
                            AppLog.Warn("markdown", "Mica 前端：" + message);
                    }
                    break;

                // host.textMenu / host.imageMenu / host.tableMenu / host.codeLanguageMenu 等右键原生菜单：
                // 当前版本不接管（WebView2 自带菜单保留），忽略即可。
                default:
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", $"Mica 通知 {method} 处理失败：{ex.Message}");
        }
    }

    private void HandleResponse(int id, JsonElement root)
    {
        TaskCompletionSource<JsonElement?>? pending;
        lock (_pending) _pending.TryGetValue(id, out pending);
        if (pending is null) return;

        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        {
            var message = ReadString(error, "message") ?? "编辑器请求失败";
            pending.TrySetException(new InvalidOperationException(message));
        }
        else
        {
            pending.TrySetResult(root.TryGetProperty("result", out var result) ? result.Clone() : null);
        }
    }

    private async Task<object> SaveNoteFromParamsAsync(JsonElement? parameters)
    {
        if (parameters is not { } p) throw new ArgumentException("缺少保存参数");
        var relPath = ReadString(p, "relPath");
        var body = ReadString(p, "body");
        if (string.IsNullOrEmpty(relPath) || body is null) throw new ArgumentException("保存参数不完整");

        var save = SaveNoteRequested ?? throw new InvalidOperationException("宿主未接保存回调");
        await _saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await save(relPath!, body).ConfigureAwait(false);
        }
        finally
        {
            _saveGate.Release();
        }

        return new { savedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
    }

    private async Task<object?> SaveImageFromParamsAsync(JsonElement? parameters)
    {
        if (parameters is not { } p) throw new ArgumentException("缺少图片参数");
        var noteAbsPath = ReadString(p, "noteAbsPath");
        var dataBase64 = ReadString(p, "dataBase64");
        var sourcePath = ReadString(p, "sourcePath");
        var ext = ReadString(p, "ext") ?? "png";
        var sourceName = ReadString(p, "sourceName");

        if (string.IsNullOrEmpty(noteAbsPath) || (string.IsNullOrEmpty(dataBase64) && string.IsNullOrEmpty(sourcePath)))
            throw new ArgumentException("图片参数不完整");

        var save = SaveImageRequested ?? throw new InvalidOperationException("宿主未接图片保存回调");
        var src = await save(noteAbsPath!, dataBase64, sourcePath, ext, sourceName).ConfigureAwait(false);
        return new { src };
    }

    // ── 发消息 ─────────────────────────────────────────────────

    /// <summary>发单向通知。</summary>
    public void Send(string method, object? parameters = null)
    {
        var msg = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null) msg["params"] = parameters;
        Post(JsonSerializer.Serialize(msg));
    }

    /// <summary>发请求并等前端回包。</summary>
    public async Task<JsonElement?> SendRequestAsync(string method, object? parameters = null, int timeoutMs = 8000)
    {
        var id = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pending) _pending[id] = tcs;

        try
        {
            var msg = new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
            };
            if (parameters is not null) msg["params"] = parameters;
            Post(JsonSerializer.Serialize(msg));

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            if (completed != tcs.Task) throw new TimeoutException($"编辑器请求 {method} 超时");
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_pending) _pending.Remove(id);
        }
    }

    /// <summary>推送当前文档（打开文件、新建草稿都走这条）。</summary>
    public void LoadDocument(string relPath, string body, string session)
        => Send("editor.load", new { relPath, body, session, paused = false });

    /// <summary>推送编辑器外观设置（字体、字号、行宽、自动保存延迟）。</summary>
    public void PushConfig(object config) => Send("editor.config", config);

    /// <summary>推送明暗主题与系统强调色。</summary>
    public void PushTheme(IDictionary<string, string> vars, bool dark)
        => Send("theme.update", new { vars, mode = dark ? "dark" : "light" });

    public void ToggleSource(bool enabled) => Send("editor.toggleSource", new { enabled });

    public void Command(string command) => Send("editor.command", new { command });

    public void Search(string action, string query = "", string replacement = "", bool caseSensitive = false)
        => Send("editor.search", new { action, query, replacement, caseSensitive });

    public void ScrollToHeading(int index) => Send("editor.scrollTo", new { index });

    public void FocusEditor(string relPath) => Send("editor.focus", new { relPath });

    public void ZoomConfig(double factor, bool wheelEnabled = true)
        => Send("editor.zoomConfig", new { factor, wheelEnabled });

    private void Reply(int id, object? result)
    {
        var msg = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        Post(JsonSerializer.Serialize(msg));
    }

    private void ReplyError(int id, int code, string message)
    {
        var msg = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new { code, message },
        };
        Post(JsonSerializer.Serialize(msg));
    }

    private void Post(string json)
    {
        try
        {
            _core.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "向 Mica 前端发消息失败：" + ex.Message);
        }
    }

    // ── JSON 小工具 ────────────────────────────────────────────

    private static string? ReadString(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static int ReadInt(JsonElement el, string name, int fallback = 0)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
            ? n
            : fallback;

    private static bool ReadBool(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v)
            && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            && v.GetBoolean();
}
