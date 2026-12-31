using System;
using System.IO;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

internal static class NetworkRecovery
{
    // 先恢复并重读 hosts，再刷新 DNS，全部成功才清除记录。失败后允许下次重试。
    internal static void RecoverHosts(string journal, string hosts, Action flush)
    {
        if (!File.Exists(journal)) return;
        ProxyHosts.Change(hosts, ProxyHosts.Clean);
        flush();
        File.Delete(journal);
    }

    // 旧版本没有记录端口。仅接受历史生成器的规范地址，活动会话要求端口完全一致。
    internal static bool MatchesPac(string? value, int port)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Port is < 1 or > 65535)
            return false;
        if (port > 0 && port != uri.Port) return false;
        return string.Equals(value, $"http://127.0.0.1:{uri.Port}/proxy.pac", StringComparison.OrdinalIgnoreCase);
    }

    // 旧脚本与第三方地址可能相同。未确认时保留脚本和备份。
    internal static bool MayRestore(string current, int activePort, string? approved)
        => MatchesPac(current, activePort) && (activePort > 0 || current == approved);

    internal static void WriteVerified(string expected, string next, Func<string> read, Action<string> write)
    {
        if (read() != expected) throw new IOException("系统代理已由其他程序更改，已停止写入。");
        write(next);
        if (read() != next) throw new IOException("无法确认系统代理写入结果，保留恢复信息。");
    }
}
