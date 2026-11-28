using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 设备指纹：给自建后端报一个「同一台机器长期不变、换机器就变」的短标识。
/// 服务端只在登记表里存它的哈希（用来按人追溯与清理孤儿对象），**不存原始信号**。
///
/// <para>
/// <b>组成（2026-11-27 改）</b>：机器级 <c>MachineGuid</c> ＋ 本机持久随机 ID。
/// </para>
///
/// <para>
/// ⚠️ 原来还掺了机器名 / 用户名 / CPU 核数 / 系统版本，这四项<b>都会变</b>：
/// 系统功能更新（build 变）、教室机改个名、换个登录账号 —— 指纹一变，
/// 三样东西同时坏：授权令牌按设备码绑定（<c>LicenseStore</c> 核对 <c>ticket.Device</c>）→
/// 显示「未激活」；教室喊话的配对码由指纹派生 → 两台机器配不上对；上传额度按设备记 → 归零重来。
/// </para>
///
/// <para>
/// 现在这两项都不会自己变：<c>MachineGuid</c> 是机器级的（重装系统才变），
/// 持久随机 ID 存在数据目录里。指纹变了不值得信任，但也没必要因为改个名字就变。
/// </para>
///
/// <para>
/// ⚠️ 不需要跟网页端算出同一个值：服务端只把它当不透明标识，不跨端比对。
/// 但**自己**的历史值必须认（见 <see cref="LegacyValue"/> / <see cref="Matches"/>），
/// 否则改公式会把已经激活的机器一次性判成未激活。
/// </para>
/// </summary>
public static class DeviceFingerprint
{
    private static string? _cached;
    private static string? _legacyCached;
    private static readonly object Gate = new();

    /// <summary>32 位十六进制以内的稳定标识（进程内只算一次）。</summary>
    public static string Value
    {
        get
        {
            lock (Gate)
            {
                return _cached ??= Compute();
            }
        }
    }

    /// <summary>
    /// 旧版公式算出来的指纹（掺了机器名 / 用户名 / CPU / 系统版本的那些）。
    /// <para>
    /// 只用于**迁移**：换公式会让指纹的值变一次，本机已存的令牌（绑的是旧值）就认不出了。
    /// 读令牌时旧值也认，等下一次激活成功自然换成新值。
    /// </para>
    /// </summary>
    public static string LegacyValue
    {
        get
        {
            lock (Gate)
            {
                return _legacyCached ??= ComputeLegacy();
            }
        }
    }

    /// <summary>令牌里记的设备码是否就是本机（新旧两种算法都认）。</summary>
    public static bool Matches(string? device)
    {
        if (string.IsNullOrWhiteSpace(device)) return false;

        return string.Equals(device, Value, StringComparison.Ordinal)
               || string.Equals(device, LegacyValue, StringComparison.Ordinal);
    }

    private static string Compute()
    {
        var parts = string.Join('|', PersistedId(), MachineGuid());
        return Short(parts);
    }

    /// <summary>旧公式，只为兼容已签发的令牌（⛔ 不要再往里加东西）。</summary>
    private static string ComputeLegacy()
    {
        var parts = string.Join('|',
            PersistedId(),
            Environment.MachineName,
            Environment.UserName,
            Environment.ProcessorCount.ToString(),
            Environment.OSVersion.VersionString);

        return Short(parts);
    }

    private static string Short(string parts)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(parts));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    /// <summary>
    /// 机器级 GUID（重装系统才变）。读不到就用空串 —— 这时指纹退化成「持久随机 ID」，
    /// 仍然可用，只是同一台机器重装前重装后无法区分（本来就是重装后的新机器）。
    /// </summary>
    private static string MachineGuid()
    {
        try
        {
            // 显式要 64 位视图：32 位进程读 HKLM\SOFTWARE 会被重定向到 Wow6432Node，那里没有这一项
            using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
                Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);

            using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", writable: false);
            return key?.GetValue("MachineGuid") as string ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string PersistedId()
    {
        var path = Path.Combine(Core.AppPaths.DataDir, "device-id.txt");
        try
        {
            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path).Trim();
                if (existing.Length == 32 && existing.All(Uri.IsHexDigit)) return existing;
            }

            var fresh = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Directory.CreateDirectory(Core.AppPaths.DataDir);
            File.WriteAllText(path, fresh);
            return fresh;
        }
        catch
        {
            // 写不进去（只读盘 / 权限不足）就退回「本次运行内有效」——少一点稳定性，不影响上传
            return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }
    }
}
