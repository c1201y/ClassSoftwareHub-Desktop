using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>
/// 这台机器能不能装「不含运行时」的瘦包（2026-12-06）。
///
/// <para>
/// 瘦包是框架依赖发布：本机必须已经有 <b>.NET 10 桌面运行时</b>与 <b>Windows App Runtime 2.5+</b>。
/// 缺任何一样，装上去就是打不开 —— 而且是以"更新完应用起不来"的形式出现，比不更新更糟。
/// </para>
/// <para>
/// 所以更新器选包之前先问这里：能跑才优先下瘦包，否则老老实实下完整包。
/// 只装了完整包的老用户机器上**通常没有**这两样（完整包是自包含的，不写系统级运行时），
/// 这里就会答"不能"，于是继续下完整包 —— 这正是期望行为。
/// </para>
/// </summary>
public static class SlimPackageGate
{
    /// <summary>本机是否满足瘦包的运行前提。</summary>
    public static bool CanRunSlim()
    {
        try
        {
            return HasDotNet10Desktop() && HasWindowsAppRuntime25();
        }
        catch
        {
            // 判断不了就当不能 —— 宁可多下 40 MB，也不要让用户更新完打不开。
            return false;
        }
    }

    /// <summary>
    /// 有没有 .NET 10 桌面运行时。
    /// 按目录判断，不查注册表：.NET 5+ 的 sharedfx 在很多机器上不写 SSE 键（本机就没有）。
    /// </summary>
    private static bool HasDotNet10Desktop()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet", "shared", "Microsoft.WindowsDesktop.App"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "dotnet", "shared", "Microsoft.WindowsDesktop.App"),
        };

        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;

                // 目录名就是版本号（10.0.12 之类），主版本 10 即可。
                var hit = Directory.EnumerateDirectories(root)
                    .Select(Path.GetFileName)
                    .Any(name => name is not null && name.StartsWith("10.", StringComparison.Ordinal));

                if (hit) return true;
            }
            catch
            {
                // 某个位置读不到就试下一个
            }
        }

        return false;
    }

    /// <summary>
    /// 有没有 Windows App Runtime 2.5 或更高。
    /// 看当前用户的 AppModel 包仓库（普通权限可读），框架包名形如
    /// <c>Microsoft.WindowsAppRuntime.2_2.5.1.0_x64__8wekyb3d8bbwe</c>。
    /// </summary>
    private static bool HasWindowsAppRuntime25()
    {
        const string repo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        using var key = Registry.CurrentUser.OpenSubKey(repo);
        if (key is null) return false;

        foreach (var name in key.GetSubKeyNames())
        {
            if (!name.StartsWith("Microsoft.WindowsAppRuntime.2_", StringComparison.OrdinalIgnoreCase)) continue;

            // 从 "Microsoft.WindowsAppRuntime.2_<版本>_<arch>__<publisher>" 里取版本
            var rest = name["Microsoft.WindowsAppRuntime.2_".Length..];
            var versionText = rest.Split('_')[0];

            if (Version.TryParse(versionText, out var version) && version >= new Version(2, 5))
                return true;
        }

        return false;
    }
}
