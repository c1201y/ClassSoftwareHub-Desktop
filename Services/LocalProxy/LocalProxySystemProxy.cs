using System;
using System.Runtime.InteropServices;
using System.Text;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.Win32;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>GitHub 本地加速的两种模式：软件加速（默认，仅本软件）与全局加速（系统代理 + 本地证书）。</summary>
public static class LocalProxyModes
{
    public const string Software = "software";
    public const string Global = "global";

    public static string Normalize(string? mode)
        => string.Equals(mode?.Trim(), Global, StringComparison.OrdinalIgnoreCase) ? Global : Software;

    public static string DisplayName(string? mode)
        => Normalize(mode) == Global ? "全局加速" : "软件加速";
}

/// <summary>
/// 全局加速的系统代理（PAC）接管（2026-12-26 加）。
///
/// <para>
/// 做法与 Watt Toolkit 的「系统代理模式」同路：只把 GitHub 白名单主机写进本地 PAC，
/// 其余地址一律 DIRECT —— 不碰 hosts、不改路由，只改当前用户的 AutoConfigURL，
/// 关闭 / 退出 / 切换回软件加速时按备份原值还原（备份存在 settings.json）。
/// </para>
/// <para>
/// ⛔ 若本机原本就配置了别的自动代理脚本（校园网 PAC 等），不覆盖它 —— 直接拒绝启用并说明原因。
/// </para>
/// </summary>
public static class LocalProxySystemProxy
{
    private const string InetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const int InternetOptionRefresh = 37;
    private const int InternetOptionSettingsChanged = 39;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private static readonly object Gate = new();
    private static bool _applied;
    private static int _appliedPort;

    /// <summary>当前进程是否已接管系统自动代理。</summary>
    public static bool IsApplied
    {
        get { lock (Gate) return _applied; }
    }

    public static int AppliedPort
    {
        get { lock (Gate) return _appliedPort; }
    }

    public static string PacUrl(int port) => $"http://127.0.0.1:{port}/proxy.pac";

    private static bool IsOurPac(string value) => NetworkRecovery.MayRestore(value, _appliedPort, null);

    /// <summary>生成 PAC：只把 GitHub 白名单主机交给本地代理，其余直连。</summary>
    public static string BuildPac(int port)
    {
        var sb = new StringBuilder();
        sb.AppendLine("function FindProxyForURL(url, host) {");
        sb.AppendLine("    host = host.toLowerCase();");
        foreach (var allowed in LocalProxyPolicy.AllowedHosts)
            sb.AppendLine($"    if (host === \"{allowed}\") return \"PROXY 127.0.0.1:{port}\";");
        sb.AppendLine("    return \"DIRECT\";");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>开启系统代理接管；本机已有别的自动代理脚本时拒绝并给出原因。</summary>
    public static bool Enable(int port, out string error)
    {
        error = "";
        lock (Gate)
        {
            try
            {
                var current = ReadAutoConfig();
                if (!string.IsNullOrWhiteSpace(current) && !IsOurPac(current))
                {
                    error = "本机已设置其他自动代理脚本，无法同时启用全局加速。";
                    return false;
                }

                var settings = App.Settings.Current;
                if (!_applied)
                {
                    settings.LocalProxyAutoConfigBackupValid = !string.IsNullOrWhiteSpace(current);
                    settings.LocalProxyAutoConfigBackup = current;
                }

                NetworkRecovery.WriteVerified(current, PacUrl(port), ReadAutoConfig, WriteAutoConfig);
                App.Settings.Save();
                _applied = true;
                _appliedPort = port;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    /// <summary>还原系统自动代理（按启用前保存的原值写回）。</summary>
    public static void Disable() => Restore(false);

    // 对话框只由前台启动入口提供，等待选择时不持有代理锁。
    internal static void ConfirmLegacyRecovery(Func<string, bool> confirm)
    {
        try
        {
            var candidate = ReadAutoConfig();
            if (!IsApplied && NetworkRecovery.MatchesPac(candidate, 0) && confirm(candidate))
                Restore(true, candidate);
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", "检查旧版系统代理失败：" + ex.Message);
        }
    }

    private static void Restore(bool startup, string? approved = null)
    {
        lock (Gate)
        {
            try
            {
                var settings = App.Settings.Current;
                var current = ReadAutoConfig();
                if (approved != null && (_applied || current != approved)) return;
                var owned = NetworkRecovery.MayRestore(current, _appliedPort, approved);
                if (!owned && NetworkRecovery.MatchesPac(current, 0))
                {
                    _applied = false;
                    _appliedPort = 0;
                    return;
                }
                if (owned)
                {
                    var restore = settings.LocalProxyAutoConfigBackupValid ? settings.LocalProxyAutoConfigBackup : "";
                    NetworkRecovery.WriteVerified(current, restore ?? "", ReadAutoConfig, WriteAutoConfig);
                }

                if ((owned && startup) || settings.LocalProxyAutoConfigBackupValid || !string.IsNullOrEmpty(settings.LocalProxyAutoConfigBackup))
                {
                    settings.LocalProxyAutoConfigBackupValid = false;
                    settings.LocalProxyAutoConfigBackup = "";
                    App.Settings.Save();
                }
                _applied = false;
                _appliedPort = 0;
                if (owned && startup) AppLog.Info("local-proxy", "已清理上次遗留的系统代理脚本");
            }
            catch (Exception ex)
            {
                AppLog.Warn("local-proxy", "恢复系统代理设置失败：" + ex.Message);
            }
        }
    }

    /// <summary>
    /// 仅自动清理能确定归属的 PAC。无端口记录时交给前台确认。
    /// </summary>
    public static void CleanupStaleOnStartup() => Restore(true);

    private static string ReadAutoConfig()
    {
        // 读取异常交给调用方，不能把失败误判成空配置并丢弃备份。
        using var key = Registry.CurrentUser.OpenSubKey(InetKey, false);
        return key?.GetValue("AutoConfigURL") as string ?? "";
    }

    private static void WriteAutoConfig(string value)
    {
        using var key = Registry.CurrentUser.OpenSubKey(InetKey, true) ?? Registry.CurrentUser.CreateSubKey(InetKey);
        if (key is null) throw new InvalidOperationException("系统代理设置不可写。");

        if (string.IsNullOrWhiteSpace(value)) key.DeleteValue("AutoConfigURL", throwOnMissingValue: false);
        else key.SetValue("AutoConfigURL", value, RegistryValueKind.String);

        try
        {
            InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        catch
        {
            // 通知失败不影响注册表写入，浏览器下次读设置时仍会生效
        }
    }
}
