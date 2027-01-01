using System;
using System.Collections.Generic;
using System.Linq;
using ClassSoftwareHub.Desktop.Services.Updating;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>
/// 更新选包的纯规则：把一次发布里的安装包排成「本次能按顺序尝试的候选清单」。
///
/// <para>规则（2027-01-01 定）：</para>
/// <list type="bullet">
/// <item>运行库不齐 → 不推瘦包，只剩完整包；</item>
/// <item>当前是完整包：只有「运行库齐备 + 本次是新版本」才把瘦包排前面，装着瘦包时顺带迁移；</item>
/// <item>当前是瘦包：运行库齐备就瘦包优先，完整包永远排在后面兜底；</item>
/// <item>本版本被标记「改用完整包」（上次瘦包装失败）→ 只给完整包；</item>
/// <item>发布缺所需包型 → 返回空清单，由调用方明确提示，不当成「已是最新」。</item>
/// </list>
/// <para>本类不碰文件、不碰注册表，状态由调用方算好传进来，测试可直接覆盖。</para>
/// </summary>
public static class UpdateCandidatePicker
{
    private enum PkgArch { Unknown, X86, X64, Arm64 }

    /// <summary>从文件名识别目标架构；识别不出按 Unknown（单架构发布）。</summary>
    private static PkgArch ArchOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("arm64") || n.Contains("aarch64")) return PkgArch.Arm64;
        if (n.Contains("x64") || n.Contains("x86_64") || n.Contains("x86-64")
            || n.Contains("amd64") || n.Contains("win64")) return PkgArch.X64;
        if (n.Contains("x86") || n.Contains("win32") || n.Contains("i386") || n.Contains("i686"))
            return PkgArch.X86;
        return PkgArch.Unknown;
    }

    /// <summary>当前进程架构（WOW64 下为 X86）。</summary>
    private static PkgArch CurrentArch() => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => PkgArch.Arm64,
        System.Runtime.InteropServices.Architecture.X64 => PkgArch.X64,
        System.Runtime.InteropServices.Architecture.X86 => PkgArch.X86,
        _ => PkgArch.Unknown,
    };

    internal static bool IsNeutral(string name) => ArchOf(name) == PkgArch.Unknown;
    internal static bool Compatible(string name) => IsNeutral(name) || ArchOf(name) == CurrentArch();

    internal static bool Eligible(string name, bool ready, bool full, bool newer, bool preferFull) =>
        Compatible(name) && (!IsSlimName(name) || (ready && !preferFull &&
            (!full || (newer && name.Contains("-slim-m1-", StringComparison.OrdinalIgnoreCase)))));

    public const string SlimMarker = "-slim";

    public static bool IsSlimName(string? fileName) =>
        fileName != null && fileName.IndexOf(SlimMarker, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <param name="packages">一次发布里解析出的安装包（可含瘦包与完整包）。</param>
    /// <param name="runtimeReady">瘦包运行库四项是否齐备。</param>
    /// <param name="currentIsSelfContained">当前安装目录是不是完整包形态。</param>
    /// <param name="migrationAllowed">本次是否允许完整包顺带迁移到瘦包（只有比当前新的版本才允许）。</param>
    /// <param name="preferFull">本版本是否被标记「改用完整包」。</param>
    public static IReadOnlyList<UpdatePackage> Pick(
        IEnumerable<UpdatePackage> packages,
        bool runtimeReady,
        bool currentIsSelfContained,
        bool migrationAllowed,
        bool preferFull)
    {
        var slim = new List<UpdatePackage>();
        var full = new List<UpdatePackage>();
        foreach (var package in packages)
            if (Eligible(package.Name, runtimeReady, currentIsSelfContained, migrationAllowed, preferFull))
                (IsSlimName(package.Name) ? slim : full).Add(package);

        var ordered = new List<UpdatePackage>(full.Count + slim.Count);
        ordered.AddRange(slim);
        ordered.AddRange(full);
        return ordered;
    }
}
