using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Management.Deployment;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 扫描到的一个可添加快捷项。
/// <para>
/// <c>Path</c> 可能是文件路径，也可能是 <c>shell:AppsFolder\&lt;AUMID&gt;</c> ——
/// 商店应用没有 .exe 入口，只能靠应用模型 ID 启动，
/// <see cref="PinnedAppLauncher.IsShellItem"/> 那条分支已经认这种写法。
/// </para>
/// </summary>
public sealed record ScannedApp(string Name, string Path);

/// <summary>
/// 扫描本机能点开的应用。两条来源（2026-11-28 补第二条）：
/// <list type="number">
/// <item>开始菜单与桌面上的快捷方式 —— Win32 程序的事实标准，Windows 自己的开始菜单与搜索也靠它；</item>
/// <item>AppX / 商店应用 —— 走 <see cref="PackageManager"/> 的包清单，这类程序没有 .lnk，
///       只能从 <c>AppListEntry</c> 里拿名字与应用模型 ID。</item>
/// </list>
/// 不读注册表卸载项：那里面混着运行库、补丁和卸载程序，列出来反而更难找。
/// </summary>
public static class InstalledAppScanner
{
    /// <summary>明显不是应用的条目，扫到直接丢掉。</summary>
    private static readonly string[] NoiseWords =
    {
        "卸载", "uninstall", "readme", "说明", "帮助", "help", "文档",
        "documentation", "更新", "update", "官网", "website", "许可", "license",
        "release notes", "changelog", "命令行提示", "关于",
    };

    /// <summary>返回去重后的应用清单，按名称排序。</summary>
    public static List<ScannedApp> Scan()
    {
        var found = new List<ScannedApp>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ScanShortcuts(found, seenNames, seenPaths);
        ScanPackages(found, seenNames);

        Core.AppLog.Info("scan",
            $"共 {found.Count} 个（商店 {found.Count(a => a.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))} 个）");

        return found
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>开始菜单、桌面上的 .lnk。名字优先用 shell 的显示名（中文系统里就是「文件资源管理器」）。</summary>
    private static void ScanShortcuts(List<ScannedApp> found, HashSet<string> seenNames, HashSet<string> seenPaths)
    {
        foreach (var root in Roots())
        {
            if (!Directory.Exists(root)) continue;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.System,
                });
            }
            catch
            {
                continue;
            }

            foreach (var file in SafeEnumerate(files))
            {
                if (!seenPaths.Add(file)) continue;

                var fallback = System.IO.Path.GetFileNameWithoutExtension(file).Trim();
                if (fallback.Length == 0) continue;
                if (IsNoise(fallback)) continue;

                // shell 的显示名才是用户在开始菜单里看到的那一行；.lnk 文件名常常是英文的。
                var name = ShellDisplayName(file);
                if (name.Length == 0) name = fallback;

                if (IsNoise(name)) continue;
                if (!seenNames.Add(name)) continue;      // 同一个应用在用户/公共开始菜单各有一份

                found.Add(new ScannedApp(name, file));
            }
        }
    }

    /// <summary>
    /// 商店应用：从已安装包清单里取有开始菜单入口的那些。
    /// 框架包、资源包、没有 <c>AppListEntry</c> 的包都跳过（它们点不开）。
    /// </summary>
    private static void ScanPackages(List<ScannedApp> found, HashSet<string> seenNames)
    {
        try
        {
            var manager = new PackageManager();

            foreach (var package in manager.FindPackagesForUser(string.Empty))
            {
                try
                {
                    if (package.IsFramework || package.IsResourcePackage) continue;

                    var entries = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
                        ? package.GetAppListEntries()
                        : package.GetAppListEntriesAsync().AsTask().GetAwaiter().GetResult();
                    foreach (var entry in entries)
                    {
                        if (entry is null) continue;

                        var aumid = entry.AppUserModelId;
                        if (string.IsNullOrWhiteSpace(aumid)) continue;

                        var name = entry.DisplayInfo?.DisplayName?.Trim() ?? "";
                        if (name.Length == 0) continue;
                        if (name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsNoise(name)) continue;

                        var path = "shell:AppsFolder\\" + aumid;
                        if (!seenNames.Add(name)) continue;

                        found.Add(new ScannedApp(name, path));
                    }
                }
                catch
                {
                    // 单个包读不出来（权限、损坏）就跳过，不影响其余
                }
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("scan", "商店应用枚举失败：" + ex.Message);
        }
    }

    /// <summary>扫描范围：公共开始菜单、当前用户开始菜单、公共桌面、当前用户桌面。</summary>
    private static IEnumerable<string> Roots()
    {
        yield return SafeFolder(Environment.SpecialFolder.CommonStartMenu, "Programs");
        yield return SafeFolder(Environment.SpecialFolder.StartMenu, "Programs");
        yield return SafeFolder(Environment.SpecialFolder.CommonDesktopDirectory);
        yield return SafeFolder(Environment.SpecialFolder.DesktopDirectory);
    }

    private static string SafeFolder(Environment.SpecialFolder folder, string? sub = null)
    {
        try
        {
            var path = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(path)) return "";
            return sub is null ? path : System.IO.Path.Combine(path, sub);
        }
        catch
        {
            return "";
        }
    }

    private static IEnumerable<string> SafeEnumerate(IEnumerable<string> files)
    {
        using var e = files.GetEnumerator();
        while (true)
        {
            string current;
            try
            {
                if (!e.MoveNext()) yield break;
                current = e.Current;
            }
            catch
            {
                yield break;      // 某些目录枚举到一半会抛，前面拿到的照常保留
            }

            yield return current;
        }
    }

    private static bool IsNoise(string name)
    {
        foreach (var word in NoiseWords)
        {
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    // ── shell 显示名（带本地化） ──────────────────────────────────────────

    private const uint SHGFI_DISPLAYNAME = 0x000000200;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
                                               ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    /// <summary>问 shell 要这个快捷方式「显示成什么名字」。取不到返回空串。</summary>
    private static string ShellDisplayName(string path)
    {
        try
        {
            var shfi = new SHFILEINFO();
            var res = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_DISPLAYNAME);
            if (res == IntPtr.Zero) return "";

            return (shfi.szDisplayName ?? "").Trim();
        }
        catch
        {
            return "";
        }
    }
}
