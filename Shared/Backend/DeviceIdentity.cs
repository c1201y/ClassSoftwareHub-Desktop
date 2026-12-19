using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ClassSoftwareHub.Shared.Backend;

/// <summary>
/// 硬件锚定的设备标识，请求头 <c>X-CSH-Did</c>。
///
/// <para>
/// 与历史设备码（<see cref="ISharedHost.LegacyDeviceCode"/>）的分工：历史码在早期上线时已被
/// 授权令牌绑定，**取值不能改**；本类是并行的第二个标识，服务端优先用它判信誉与封禁，
/// 缺失时才退回历史码。
/// </para>
///
/// <para>
/// 取值优先级：
/// </para>
/// <list type="number">
///   <item>系统级发布者标识（Win10 1607+ 的 <c>GetSystemIdForPublisher</c>）——
///         有 TPM 时锚在 TPM，有 UEFI 时锚在 UEFI，重装系统只要硬件不变就不变。</item>
///   <item><c>MachineGuid</c> + 系统卷序列号 —— Win7 / 8 / 8.1，或上一条取不到时的等效指纹。
///         MachineGuid 重装系统才变；卷序列号在"重装且格式化"时才变，两者互补。</item>
///   <item>两者全取不到（极罕见的受限环境）→ 退回历史设备码，至少跨启动稳定。</item>
/// </list>
///
/// <para>
/// 三条路最后都过同一个哈希（<see cref="Salt"/> + 原始材料 → SHA-256 → 前 16 位十六进制），
/// 对服务端永远是一个 16 字符小写串，不需要区分来源。
/// </para>
///
/// <para>
/// ⛔ 改 <see cref="Salt"/> 等于把全网设备标识全部换新，非必要不动。
/// </para>
/// </summary>
public static class DeviceIdentity
{
    /// <summary>请求头名。服务端 <c>functions/api/[[default]].js</c> 的 <c>devIdOf()</c> 读它。</summary>
    public const string Header = "X-CSH-Did";

    /// <summary>哈希前缀。改动会更换全网设备标识，非必要不动。</summary>
    private const string Salt = "csh-device-v1";

    private static readonly object Gate = new();

    private static string? _value;
    private static string _source = "pending";
    private static string _detail = "";

    /// <summary>16 位十六进制的小写设备标识（进程内只算一次）。</summary>
    public static string Value
    {
        get
        {
            lock (Gate)
            {
                if (_value is null) Resolve();
                return _value!;
            }
        }
    }

    /// <summary>用哪条路径算出来的，供关于页与日志排障。</summary>
    public static string Source
    {
        get
        {
            lock (Gate)
            {
                if (_value is null) Resolve();
                return _source;
            }
        }
    }

    /// <summary>取值过程的补充说明（系统标识那条路的成败原因），日志用。</summary>
    public static string Detail
    {
        get
        {
            lock (Gate)
            {
                if (_value is null) Resolve();
                return _detail;
            }
        }
    }

    /// <summary>日志用的一行描述，例如 <c>3b1f9c0d7a2e4f81（系统标识 + TPM）</c>。</summary>
    public static string Describe() =>
        $"{Value}（{Source}{(string.IsNullOrEmpty(Detail) ? "" : "，" + Detail)}）";

    /// <summary>
    /// 启动时预热一次：激活 WinRT 工厂是毫秒级，但需要一次 DLL 加载，
    /// 放在主窗口构造里会顶到首帧。由启动流程在后台线程调一次即可；
    /// 不调也不影响功能（首次用时惰性计算）。
    /// </summary>
    public static void WarmUp()
    {
        try { _ = Value; } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("DeviceIdentity", "Shared/Backend/DeviceIdentity.cs:103", __ex); }
    }

    private static void Resolve()
    {
        var host = SharedHost.Current;

        // ── ① 系统级发布者标识（Win10 1607+）─────────────────────────
        if (TrySystemId(out var publisherId, out var origin, out var detail) && publisherId.Length > 0)
        {
            _value = Hash("sid:" + Convert.ToHexString(publisherId));
            _source = "系统标识 + " + (string.IsNullOrEmpty(origin) ? "无" : origin);
            _detail = detail;
            SafeLog($"设备标识｜值={_value}｜来源={_source}｜依据={detail}");
            return;
        }

        if (detail.Length > 0) _detail = detail;

        // ── ② 本地等效指纹：MachineGuid + 系统卷序列号 ────────────────
        string? machineGuid = null;
        string? volumeSerial = null;

        try { machineGuid = ReadMachineGuid(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("DeviceIdentity", "Shared/Backend/DeviceIdentity.cs:126", __ex); }
        try { volumeSerial = ReadSystemVolumeSerial(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("DeviceIdentity", "Shared/Backend/DeviceIdentity.cs:127", __ex); }

        if (machineGuid is null && volumeSerial is null)
        {
            // ③ 三级信号都读不到：退回历史设备码，至少跨启动稳定
            _value = host.LegacyDeviceCode;
            _source = "退回历史设备码";
            SafeLog($"设备标识｜值={_value}｜来源={_source}｜系统标识=不可用");
            return;
        }

        _value = Hash(string.Join('|',
            "mg:" + (machineGuid ?? "-"),
            "vs:" + (volumeSerial ?? "-")));

        _source = machineGuid is not null
            ? volumeSerial is not null ? "安装码 + 卷序列号" : "安装码"
            : "卷序列号";
        _detail = _detail.Length > 0 ? _detail : "系统标识不可用";

        SafeLog($"设备标识｜值={_value}｜来源={_source}｜系统标识=不可用｜依据={_detail}");
    }

    private static string Hash(string material)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Salt + "|" + material));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    /// <summary>
    /// 系统级发布者标识。**同一份文件在两边编译**：目标平台含 WinRT 时才走系统标识，
    /// Win7 的目标框架（<c>net6.0-windows7.0</c>）没有这段投影，编译期就整段消失。
    /// </summary>
    private static bool TrySystemId(out byte[] id, out string origin, out string detail)
    {
#if WINDOWS10_0_17763_0_OR_GREATER
        try
        {
            var info = Windows.System.Profile.SystemIdentification.GetSystemIdForPublisher();
            if (info is null || info.Id is null || info.Id.Length == 0)
            {
                id = Array.Empty<byte>();
                origin = "无";
                detail = "系统未提供发布者标识";
                return false;
            }

            using var reader = Windows.Storage.Streams.DataReader.FromBuffer(info.Id);
            var bytes = new byte[info.Id.Length];
            reader.ReadBytes(bytes);

            id = bytes;
            origin = info.Source switch
            {
                Windows.System.Profile.SystemIdentificationSource.Tpm => "TPM",
                Windows.System.Profile.SystemIdentificationSource.Uefi => "UEFI",
                Windows.System.Profile.SystemIdentificationSource.Registry => "注册表",
                _ => "无",
            };
            detail = $"长度 {bytes.Length} 字节";
            return true;
        }
        catch (Exception ex)
        {
            // 精简系统上 WinRT 组件可能缺失，退回注册表路径
            id = Array.Empty<byte>();
            origin = "无";
            detail = ex.GetType().Name;
            return false;
        }
#else
        id = Array.Empty<byte>();
        origin = "无";
        detail = "目标平台不含 WinRT";
        return false;
#endif
    }

    private static void SafeLog(string message)
    {
        try { SharedHost.Current.Info("device", message); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("DeviceIdentity", "Shared/Backend/DeviceIdentity.cs:207", __ex); }
    }

    /// <summary>
    /// <c>HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid</c> —— 安装系统时生成，重装才变。
    /// 显式按 64 位视图读，避免 32 位进程被 WOW64 重定向到别处。
    /// </summary>
    private static string? ReadMachineGuid()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                var guid = key?.GetValue("MachineGuid") as string;
                if (!string.IsNullOrWhiteSpace(guid) && guid.Trim().Length >= 16) return guid.Trim();
            }
            catch
            {
                // 换下一个视图；两个都失败就返回 null，由上层退回历史设备码
            }
        }

        return null;
    }

    /// <summary>系统盘卷序列号 —— 与 MachineGuid 互补：重装并格式化会变，换硬件不变。</summary>
    private static string? ReadSystemVolumeSerial()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory);
        if (string.IsNullOrEmpty(root)) return null;

        if (!GetVolumeInformationW(root, null, 0, out var serial, out _, out _, null, 0)) return null;
        return serial == 0 ? null : serial.ToString("X8");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(
        string rootPathName,
        StringBuilder? volumeNameBuffer,
        int volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        StringBuilder? fileSystemNameBuffer,
        int fileSystemNameSize);
}
