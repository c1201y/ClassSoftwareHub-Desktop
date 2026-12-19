using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 首屏联网审计（2026-12-19，v1.3 清单 04）。
///
/// <para>
/// 用途：验证「功能开关关闭时首屏不因新功能联网」。启动参数带 <c>--net-audit</c>
/// （或 <c>--net-audit=秒</c>，默认 12 秒，范围 1–120）时：
/// 采样窗口内所有 .NET <see cref="HttpClient"/> 发出的请求会记下时间、阶段、方法、地址与调用点，
/// 窗口结束写入本次会话日志目录的 <c>net-audit.log</c> 并自动退出（退出码 0）。
/// 审计模式按「静默启动」处理（与 <c>--minimized</c> 一致，不改任何设置）；
/// 即使已有实例在运行也独立采样，不转交参数。
/// </para>
/// <para>
/// 说明：只覆盖 .NET HttpClient；WebView2 与系统网络栈（如系统更新检查之外的 SDK 调用）不在此列。
/// 不开启该参数时本类不订阅任何事件，零开销。
/// </para>
/// <para>
/// ⛔ 报告仅写本地日志目录，绝不上报。
/// </para>
/// </summary>
public static class NetAudit
{
    public const string Switch = "--net-audit";
    private const int DefaultSeconds = 12;

    private sealed record Entry(double AtSeconds, string Phase, string Method, string Url, string Origin);

    private static readonly object Gate = new();
    private static readonly List<Entry> Entries = new();
    private static readonly Stopwatch Clock = new();
    private static readonly List<IDisposable> Subscriptions = new();
    private static IDisposable? _allListenersSub;
    private static Timer? _timer;
    private static string _phase = "首屏";
    private static int _active;
    private static int _written;

    /// <summary>本次进程是否以审计模式启动（由参数决定，不读设置）。</summary>
    public static bool Requested { get; private set; }

    /// <summary>采样窗口秒数。</summary>
    public static int WindowSeconds { get; private set; } = DefaultSeconds;

    /// <summary>解析启动参数里的 <c>--net-audit[=秒]</c>。返回是否命中。</summary>
    public static bool TryParse(string[]? argv, out int seconds)
    {
        seconds = DefaultSeconds;
        if (argv is null) return false;
        var found = false;
        foreach (var a in argv)
        {
            if (a.Equals(Switch, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                continue;
            }
            if (a.StartsWith(Switch + "=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(a[(Switch.Length + 1)..], out var n))
            {
                found = true;
                seconds = Math.Clamp(n, 1, 120);
            }
        }
        return found;
    }

    /// <summary>开始采样（只会生效一次）。</summary>
    public static void Start(int seconds)
    {
        if (Interlocked.Exchange(ref _active, 1) == 1) return;
        Requested = true;
        WindowSeconds = Math.Clamp(seconds, 1, 120);
        Clock.Restart();
        try
        {
            _allListenersSub = DiagnosticListener.AllListeners.Subscribe(new AllListenerObserver());
            AppLog.Info("netaudit", $"首屏联网审计开始：窗口 {WindowSeconds} 秒，仅记录 .NET HttpClient 请求");
        }
        catch (Exception ex)
        {
            AppLog.Swallow("netaudit", "NetAudit.Start", ex);
        }

        _timer = new Timer(_ => FinishAndExit(), null,
            TimeSpan.FromSeconds(WindowSeconds), Timeout.InfiniteTimeSpan);
    }

    private static void FinishAndExit()
    {
        FlushIfActive();
        try { Environment.Exit(0); } catch { /* 退出失败交给运行时 */ }
    }

    /// <summary>切换阶段标签（如首次激活后调用 <c>Mark("首屏后")</c>）。</summary>
    public static void Mark(string phase)
    {
        if (Volatile.Read(ref _active) == 0) return;
        lock (Gate)
        {
            if (!string.IsNullOrWhiteSpace(phase)) _phase = phase;
        }
    }

    /// <summary>若处于审计模式且尚未写报告，补写一次（进程退出时兜底）。</summary>
    public static void FlushIfActive()
    {
        if (Volatile.Read(ref _active) == 0) return;
        if (Interlocked.Exchange(ref _written, 1) == 1) return;
        try { WriteReport(); }
        catch (Exception ex)
        {
            try { AppLog.Swallow("netaudit", "NetAudit.WriteReport", ex); } catch { /* 报告自身失败不再升级 */ }
        }
    }

    private static void OnRequestEvent(string eventName, object? payload)
    {
        if (!string.Equals(eventName, "System.Net.Http.HttpRequestOut.Start", StringComparison.Ordinal)) return;
        if (Volatile.Read(ref _active) == 0) return;
        try
        {
            HttpRequestMessage? req = null;
            if (payload is HttpRequestMessage direct) req = direct;
            else if (payload is not null)
                req = payload.GetType().GetProperty("Request")?.GetValue(payload) as HttpRequestMessage;
            if (req is null) return;

            var origin = FindCaller();
            var url = req.RequestUri?.ToString() ?? "";
            if (url.Length > 300) url = url[..300] + "…";
            var method = req.Method.Method;
            lock (Gate)
            {
                Entries.Add(new Entry(Clock.Elapsed.TotalSeconds, _phase, method, url, origin));
            }
        }
        catch (Exception ex)
        {
            try { AppLog.Swallow("netaudit", "NetAudit.OnRequest", ex); } catch { /* 审计回调不能影响业务请求 */ }
        }
    }

    private static string FindCaller()
    {
        try
        {
            var st = new StackTrace(2, false);
            var self = typeof(NetAudit).Assembly;
            foreach (var f in st.GetFrames())
            {
                var m = f.GetMethod();
                var t = m?.DeclaringType;
                if (t is null || t.Assembly != self || t == typeof(NetAudit)) continue;
                return t.Name + "." + m!.Name;
            }
        }
        catch { /* 取不到调用点不影响记录 */ }
        return "未知调用点";
    }

    private static void WriteReport()
    {
        Entry[] entries;
        string endPhase;
        lock (Gate)
        {
            entries = Entries.ToArray();
            endPhase = _phase;
        }

        var dir = Services.LogHome.Established
            ? AppLog.Dir
            : Path.Combine(Path.GetTempPath(), "ClassSoftwareHub-net-audit");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "net-audit.log");

        var sb = new StringBuilder();
        sb.AppendLine($"首屏联网审计｜窗口 {WindowSeconds}s｜版本 {ShellConfig.ShellVersion}｜{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("范围：仅 .NET HttpClient 发起的请求；WebView2 与系统网络栈不在内。");
        sb.AppendLine($"结束时阶段：{endPhase}");
        foreach (var e in entries)
            sb.AppendLine($"[+{e.AtSeconds:0.000}s][{e.Phase}] {e.Method} {e.Url}  ← {e.Origin}");

        var firstScreen = entries.Count(e => e.Phase == "首屏");
        var after = entries.Length - firstScreen;
        sb.AppendLine();
        sb.AppendLine($"合计 {entries.Length} 次（首屏阶段 {firstScreen}，首屏后 {after}）");
        foreach (var g in entries.GroupBy(e => SafeHost(e.Url)).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key}：{g.Count()} 次");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        AppLog.Info("netaudit", $"审计报告已写入 {path}：共 {entries.Length} 次请求（首屏阶段 {firstScreen}）");
    }

    private static string SafeHost(string url)
    {
        try
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "(无效地址)";
        }
        catch
        {
            return "(无效地址)";
        }
    }

    private sealed class AllListenerObserver : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener value)
        {
            try
            {
                if (!value.Name.Contains("Http", StringComparison.OrdinalIgnoreCase)
                    && !value.IsEnabled("System.Net.Http.HttpRequestOut.Start"))
                    return;
                var sub = value.Subscribe(new HttpEventObserver());
                lock (Gate) Subscriptions.Add(sub);
            }
            catch (Exception ex)
            {
                try { AppLog.Swallow("netaudit", "NetAudit.Subscribe", ex); } catch { /* 订阅失败不影响运行 */ }
            }
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }

    private sealed class HttpEventObserver : IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(KeyValuePair<string, object?> value) => OnRequestEvent(value.Key, value.Value);
        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }
}
