using System;
using System.IO;
using System.Text.Json;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.License;

/// <summary>本机授权处于什么状态。</summary>
public enum LicenseStateKind
{
    /// <summary>本机从没激活过（没有 license.json）。</summary>
    None,

    /// <summary>令牌是别的设备签发的（换机器 / 指纹变了 / 换了激活码）。</summary>
    DeviceMismatch,

    /// <summary>激活过，但令牌已经到期。</summary>
    Expired,

    /// <summary>有一份能用的令牌。</summary>
    Active,
}

/// <summary>授权状态快照（给界面用）。</summary>
/// <param name="Kind">状态类别。</param>
/// <param name="ExpiresAt">到期时间；长期有效则为 null。</param>
/// <param name="ActivatedAt">本机激活时间；旧存档没有记录则为 null。</param>
public sealed record LicenseState(LicenseStateKind Kind, DateTimeOffset? ExpiresAt, DateTimeOffset? ActivatedAt)
{
    /// <summary>距到期还有 7 天以内（界面据此提醒续期）。</summary>
    public bool ExpiringSoon => Kind == LicenseStateKind.Active
        && ExpiresAt is { } at
        && (at - DateTimeOffset.Now).TotalDays <= 7;
}

/// <summary>本机的授权凭证。</summary>
/// <param name="Token">服务端签发的授权令牌，原样带在 <c>X-CSH-Lic</c> 头里。</param>
/// <param name="ExpiresAt">到期时间（Unix 秒，0 = 长期）。</param>
/// <param name="Device">签发时用的设备码。**换了设备码这份就作废**。</param>
/// <param name="ActivatedAt">
/// 本机首次激活这个令牌的时间（Unix 秒，0 = 旧存档没有记录）。
/// <para>
/// 为什么客户端自己记：服务端只下发 <c>expiresAt</c>，令牌里没有签发时间，
/// 拿"到期日减一年"反推会因为闰年和服务端算法而不准。界面要显示的是**激活时间**而不是剩余天数
/// （2026-11-06 Nick 定），所以这个值在本地落盘。
/// </para>
/// </param>
public sealed record LicenseTicket(string Token, long ExpiresAt, string Device, long ActivatedAt = 0)
{
    /// <summary>过期了没有。0 表示长期有效。</summary>
    public bool IsExpired => ExpiresAt > 0
        && DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= ExpiresAt;

    /// <summary>到期时间，0 给 null。</summary>
    public DateTimeOffset? ExpiresAtLocal => ExpiresAt > 0
        ? DateTimeOffset.FromUnixTimeSeconds(ExpiresAt).ToLocalTime()
        : null;

    /// <summary>激活时间，0（旧存档）给 null。</summary>
    public DateTimeOffset? ActivatedAtLocal => ActivatedAt > 0
        ? DateTimeOffset.FromUnixTimeSeconds(ActivatedAt).ToLocalTime()
        : null;
}

/// <summary>
/// 授权令牌的本地存放（<c>%LOCALAPPDATA%\ClassSoftwareHub\license.json</c>）。
///
/// <para>
/// 两条规矩，都是从后端文档抄回来的：
/// </para>
/// <list type="number">
///   <item><b>令牌和设备码绑死</b>：服务端验签时会比对设备码，换了机器令牌就无效。
///         所以读的时候一定要核对，不能只看有没有文件 —— 否则换机之后会一直拿着废令牌去撞 403。</item>
///   <item><b>写入要原子</b>：文档的故障表里有一条「官方包偶发 403，重启后恢复 —— 令牌被旧值覆盖」。
///         先写临时文件再整体替换，避免半个 JSON 落盘。</item>
/// </list>
///
/// <para>
/// ⛔ 这里存的是**服务端给的凭证**，不是密钥，没有加密的必要 —— 加密了也挡不住本机用户，
/// 反而会让"换机重新激活"这种事变得没法排查。2026-11-04。
/// </para>
/// </summary>
public static class LicenseStore
{
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Path => System.IO.Path.Combine(AppPaths.DataDir, "license.json");

    /// <summary>
    /// 当前可用的令牌；没有、过期、或设备码对不上都返回 null。
    /// </summary>
    public static LicenseTicket? Current
    {
        get
        {
            lock (Gate)
            {
                var ticket = ReadRaw();
                if (ticket is null) return null;

                // ⚠️ 设备码比对要**认旧指纹**（2026-11-27）：指纹公式换过一次（见 DeviceFingerprint），
                //    本机已存的令牌绑的是旧值。不认旧值的话，一升级就把所有已激活的机器判成未激活。
                if (!DeviceFingerprint.Matches(ticket.Device))
                {
                    AppLog.Info("license", "本机保存的令牌是别的设备签发的，已忽略");
                    return null;
                }

                if (ticket.IsExpired)
                {
                    AppLog.Info("license", $"令牌已于 {ticket.ExpiresAtLocal:yyyy-MM-dd HH:mm} 过期");
                    return null;
                }

                return ticket;
            }
        }
    }

    /// <summary>有没有一份**能用的**令牌。</summary>
    public static bool HasValid => Current is not null;

    /// <summary>
    /// 本机授权的**状态**（不塌缩成"有 / 没有"）。
    /// <para>
    /// 为什么要单独一个：<see cref="Current"/> 把「没装过」「设备码对不上」「已过期」三种情况
    /// 全返回 null，界面因此分不出来 —— 官方包过期后仍显示「在线服务可直接使用」，
    /// 还藏掉「输入激活码」，用户既看不到到期也找不到续期的入口（2026-11-27 修）。
    /// </para>
    /// </summary>
    public static LicenseState State
    {
        get
        {
            lock (Gate)
            {
                var ticket = ReadRaw();
                if (ticket is null) return new LicenseState(LicenseStateKind.None, null, null);

                if (!DeviceFingerprint.Matches(ticket.Device))
                    return new LicenseState(LicenseStateKind.DeviceMismatch, null, null);

                var activated = ticket.ActivatedAtLocal;

                if (ticket.IsExpired)
                    return new LicenseState(LicenseStateKind.Expired, ticket.ExpiresAtLocal, activated);

                return new LicenseState(LicenseStateKind.Active, ticket.ExpiresAtLocal, activated);
            }
        }
    }

    /// <summary>保存服务端下发的令牌。空值直接忽略（服务端没下发就别动已有的）。</summary>
    public static bool Save(string? token, long expiresAt, string? device = null)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;

        lock (Gate)
        {
            try
            {
                var trimmed = token.Trim();

                // 同一个令牌再次下发（刷新、重连）时保留原来的激活时间；
                // 换了令牌（更换激活码）才算一次新的激活。2026-11-06
                var activatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var previous = ReadRaw();
                if (previous is not null
                    && string.Equals(previous.Token, trimmed, StringComparison.Ordinal)
                    && previous.ActivatedAt > 0)
                {
                    activatedAt = previous.ActivatedAt;
                }

                var ticket = new LicenseTicket(
                    trimmed,
                    expiresAt,
                    string.IsNullOrWhiteSpace(device) ? DeviceFingerprint.Value : device.Trim(),
                    activatedAt);

                Directory.CreateDirectory(AppPaths.DataDir);

                var temp = Path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(ticket, Json));

                // 整体替换：写到一半崩了也不会留下半个文件
                File.Move(temp, Path, overwrite: true);

                AppLog.Info("license", $"令牌已保存（到期 {ticket.ExpiresAtLocal:yyyy-MM-dd HH:mm}）");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Exception("license", ex, "保存授权令牌");
                return false;
            }
        }
    }

    /// <summary>清掉本地凭证（换激活码、或用户主动退出授权时用）。</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            try { if (File.Exists(Path)) File.Delete(Path); }
            catch (Exception ex) { AppLog.Exception("license", ex, "清除授权令牌"); }
        }
    }

    private static LicenseTicket? ReadRaw()
    {
        string text;
        try
        {
            if (!File.Exists(Path)) return null;
            text = File.ReadAllText(Path);
        }
        catch (Exception ex)
        {
            AppLog.Exception("license", ex, "读取授权令牌");
            return null;
        }

        if (string.IsNullOrWhiteSpace(text)) return null;

        LicenseTicket? ticket;
        try
        {
            ticket = JsonSerializer.Deserialize<LicenseTicket>(text);
        }
        catch (JsonException ex)
        {
            AppLog.Exception("license", ex, "解析授权令牌，格式损坏");
            try { File.Delete(Path); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("LicenseStore", "Services/License/LicenseStore.cs:236", __ex); }
            return null;
        }

        if (ticket is null || string.IsNullOrWhiteSpace(ticket.Token)) return null;
        return ticket;
    }
}
