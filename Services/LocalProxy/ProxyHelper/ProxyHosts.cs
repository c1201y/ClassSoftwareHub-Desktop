using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

internal static class ProxyHosts
{
    const string Begin = "# ClassSoftwareHub Proxy Acceleration BEGIN";
    const string End = "# ClassSoftwareHub Proxy Acceleration END";
    const string Joined = " [added newline]";

    // Latin1 只作字节的一一映射，保留未知编码、BOM 以及原始换行。
    internal static byte[] Clean(byte[] bytes)
    {
        var s = Encoding.Latin1.GetString(bytes);
        int start = s.IndexOf(Begin, StringComparison.Ordinal);
        int end = s.IndexOf(End, StringComparison.Ordinal);
        if (start < 0 && end < 0) return bytes;
        if (start < 0 || end <= start || (start > 0 && s[start-1] != '\n')
            || s.LastIndexOf(Begin, StringComparison.Ordinal) != start
            || s.LastIndexOf(End, StringComparison.Ordinal) != end)
            throw new IOException("hosts 标记异常，未修改原文件。");
        int after = end + End.Length;
        if (after < s.Length && s[after] == '\r') after++;
        if (after < s.Length && s[after++] != '\n') throw new IOException("hosts 尾标记异常。");
        var lines = s[start..end].Split('\n');
        bool joined = lines[0].TrimEnd('\r') == Begin + Joined;
        if ((!joined && lines[0].TrimEnd('\r') != Begin) || lines[^1] != "" ||
            lines.Skip(1).SkipLast(1).Any(l => !l.StartsWith("127.0.0.1 ", StringComparison.Ordinal)))
            throw new IOException("hosts 区块含未知内容，已保留原文件。");
        if (joined && start >= 2 && s[start-2] == '\r') start -= 2;
        return Encoding.Latin1.GetBytes(s.Remove(start, after-start));
    }

    internal static byte[] Append(byte[] bytes, IEnumerable<string> domains)
    {
        var clean = Clean(bytes);
        bool joined = clean.Length > 0 && clean[^1] != '\n';
        var block = (joined ? "\r\n" + Begin + Joined : Begin) + "\r\n"
            + string.Join("\r\n", domains.Select(d => "127.0.0.1 " + d)) + "\r\n" + End + "\r\n";
        return clean.Concat(Encoding.ASCII.GetBytes(block)).ToArray();
    }

    internal static void Change(string path, Func<byte[],byte[]> transform)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("无法自动修改重定向的 hosts 文件。");
        var old = File.ReadAllBytes(path);
        var next = transform(old);
        if (old.AsSpan().SequenceEqual(next)) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(next);
                stream.Flush(true);
            }
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(old))
                throw new IOException("hosts 已被其他程序更改，请重试。");
            File.Replace(temp, path, null);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(next))
                throw new IOException("hosts 写入结果无法确认。");
        }
        finally { File.Delete(temp); }
    }
}
