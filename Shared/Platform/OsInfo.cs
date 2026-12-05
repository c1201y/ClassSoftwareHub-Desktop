using System;
using System.Runtime.InteropServices;

namespace ClassSoftwareHub.Shared.Platform;

/// <summary>
/// 操作系统版本探测 —— 共享层自己的一份最小实现，只提供"版本号与代次"判定。
///
/// <para>
/// ⛔ 为什么不用 <c>Environment.OSVersion</c>：.NET 读到 exe 清单里的 <c>supportedOS</c> 之后
/// 会把版本"兼容性上报"成 6.2（Win8），Win7 上会直接误判；必须走 <c>RtlGetVersion</c>。
/// </para>
///
/// <para>
/// 这里刻意**不搬**移植版 <c>Platform/OsInfo</c> 的其余部分（DWM 材质、显卡枚举、模拟开关）——
/// 那些是界面层的事，而且依赖平台专用 P/Invoke。共享层只要版本号这一件事。
/// </para>
/// </summary>
public static class OsInfo
{
    private static readonly Version Raw = Read();

    /// <summary>真实内核版本，例如 Win7 SP1 = 6.1.7601，Win11 = 10.0.26100。</summary>
    public static Version Version => Raw;

    public static bool IsWindows7 => Raw.Major == 6 && Raw.Minor == 1;

    public static bool IsWindows8OrLater =>
        Raw.Major > 6 || (Raw.Major == 6 && Raw.Minor >= 2);

    public static bool IsWindows10OrLater => Raw.Major >= 10;

    /// <summary>Windows 11（内核仍报 10.0，靠 build 号区分：22000 起）。</summary>
    public static bool IsWindows11 => Raw.Major >= 10 && Raw.Build >= 22000;

    /// <summary>日志用的一行描述，例如「Windows 10 (10.0.19045)」。</summary>
    public static string Describe()
    {
        var name = Raw.Major switch
        {
            >= 10 when Raw.Build >= 22000 => "Windows 11",
            >= 10 => "Windows 10",
            6 when Raw.Minor >= 3 => "Windows 8.1",
            6 when Raw.Minor == 2 => "Windows 8",
            6 when Raw.Minor == 1 => "Windows 7",
            6 => "Windows Vista",
            _ => "Windows",
        };

        return $"{name} ({Raw})";
    }

    private static Version Read()
    {
        try
        {
            var info = new OsVersionInfo { Size = (uint)Marshal.SizeOf<OsVersionInfo>() };
            if (RtlGetVersion(ref info) == 0)
                return new Version((int)info.Major, (int)info.Minor, (int)info.Build);
        }
        catch
        {
            // ntdll 取不到（理论上不会）→ 退回托管 API，至少不致崩
        }

        return Environment.OSVersion.Version;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OsVersionInfo
    {
        public uint Size;
        public uint Major;
        public uint Minor;
        public uint Build;
        public uint PlatformId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string ServicePack;
    }

    [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
    private static extern int RtlGetVersion(ref OsVersionInfo versionInfo);
}
