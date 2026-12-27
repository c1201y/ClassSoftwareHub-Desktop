using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>一条加速日志：只写资源类别、线路主机与结果，⛔ 不写完整 URL、不写令牌。</summary>
public sealed record LocalProxyLogEntry(DateTime Time, string Level, string Text);

/// <summary>
/// 加速日志的内存环形缓冲（2026-12-26 加）：供页面「加速日志」控制台实时展示。
/// 最多保留最近 240 条；进程退出即消失（长期记录仍在 app.log 里）。
/// </summary>
public static class LocalProxyLog
{
    private const int Capacity = 240;

    private static readonly object Gate = new();
    private static readonly Queue<LocalProxyLogEntry> Entries = new();
    private static long _version;

    /// <summary>每次新增条目自增；页面用它判断是否需要重绘。</summary>
    public static long Version
    {
        get { lock (Gate) return _version; }
    }

    public static void Info(string text) => Add("信息", text);

    public static void Warn(string text) => Add("警告", text);

    public static void Error(string text) => Add("错误", text);

    public static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            _version++;
        }
    }

    public static IReadOnlyList<LocalProxyLogEntry> Snapshot()
    {
        lock (Gate) return Entries.ToList();
    }

    private static void Add(string level, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (Gate)
        {
            Entries.Enqueue(new LocalProxyLogEntry(DateTime.Now, level, text));
            while (Entries.Count > Capacity) Entries.Dequeue();
            _version++;
        }
    }

    /// <summary>字节数的紧凑写法（日志与流量统计共用）。</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        double value = bytes;
        string[] units = { "KB", "MB", "GB", "TB" };
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " " + units[unit - 1];
    }
}
