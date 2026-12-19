using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>
/// 一台机器能不能跑「不含运行时」的包，缺什么。
///
/// <para>
/// ⛔ 写成普通类而不是 <c>record</c>：本文件被 <c>Bootstrapper</c>（net48）链接编译，
/// net48 上 record 需要额外 polyfill。少用一个语法糖，换两处共用同一份检测逻辑。
/// </para>
/// </summary>
public sealed class RuntimeReport
{
    public RuntimeReport(
        bool desktopRuntime,
        string desktopRuntimeVersion,
        bool windowsAppRuntime,
        string windowsAppRuntimeVersion,
        bool vcRuntime)
    {
        DesktopRuntime = desktopRuntime;
        DesktopRuntimeVersion = desktopRuntimeVersion;
        WindowsAppRuntime = windowsAppRuntime;
        WindowsAppRuntimeVersion = windowsAppRuntimeVersion;
        VcRuntime = vcRuntime;

        var missing = new List<string>();
        if (!desktopRuntime) missing.Add(".NET " + RuntimeProbe.MinDesktopMajor + " 桌面运行时");
        if (!windowsAppRuntime) missing.Add("Windows App Runtime " + RuntimeProbe.MinAppRuntime + " 或更高");
        if (!vcRuntime) missing.Add("Microsoft Visual C++ 运行库（x64）");

        Missing = missing.Count == 0 ? "" : string.Join("、", missing);
        Ready = missing.Count == 0;
    }

    public bool DesktopRuntime { get; }
    public string DesktopRuntimeVersion { get; }
    public bool WindowsAppRuntime { get; }
    public string WindowsAppRuntimeVersion { get; }
    public bool VcRuntime { get; }

    /// <summary>三项齐了才算能跑。</summary>
    public bool Ready { get; }

    /// <summary>缺什么，顿号分隔；能跑时为空串。</summary>
    public string Missing { get; }

    /// <summary>给日志/弹窗用的一句话。</summary>
    public string Describe()
    {
        if (Ready)
        {
            return $".NET {DesktopRuntimeVersion}　Windows App Runtime {WindowsAppRuntimeVersion}　VC++ 已装";
        }

        return "缺少：" + Missing;
    }
}

/// <summary>
/// 运行环境探测（表2-5，2026-12-13）：**这台机器现在到底能不能跑框架依赖版的 CSH**。
///
/// <para>
/// 「有 .NET 却还是起不来」的三个真实原因，缺一都算不能跑：
/// ① <b>.NET 桌面运行时</b>（不是只有 .NET Core 运行时 —— WinUI 3 要 WindowsDesktop）；
/// ② <b>Windows App Runtime</b>（框架依赖时不随包附带，系统里没有就找不到 WinUI DLL）；
/// ③ <b>VC++ 运行库 x64</b>（Windows App SDK 的 native DLL 依赖 VCRUNTIME140_1，缺了连错误框都不出）。
/// </para>
/// <para>
/// ⛔ 以前只查了 ①，且 ② 的包名前缀只认 <c>…Runtime.2_</c> 一种写法 ——
/// 本机实际是 <c>Microsoft.WindowsAppRuntime.1.4_…</c>，一个都不匹配，等于 ② 恒为「没有」。
/// 两种包名写法都要认（见 <see cref="ParseAppRuntimeVersion"/>）。
/// </para>
/// <para>
/// ⛔ 本类放在 <c>Shared/</c>：桌面版更新器与启动壳共用，只能用 BCL + <c>Microsoft.Win32.Registry</c>，
/// 不许引用 WinUI / 桌面版任何类型。
/// </para>
/// </summary>
public static class RuntimeProbe
{
    /// <summary>.NET 桌面运行时的最低主版本。改 TFM 时这里跟着改。</summary>
    public const int MinDesktopMajor = 10;

    /// <summary>Windows App Runtime 的最低版本（BUILDING.md 的瘦包口径：2.5+）。</summary>
    public static readonly Version MinAppRuntime = new(2, 5);

    public static RuntimeReport Check()
    {
        var desktop = FindDesktopRuntime();
        var appRuntime = FindWindowsAppRuntime();

        return new RuntimeReport(
            desktop is not null, desktop ?? "未找到",
            appRuntime is not null, appRuntime ?? "未找到",
            HasVcRuntime());
    }

    // ── .NET 桌面运行时 ──────────────────────────────────────

    /// <summary>
    /// 找 .NET 桌面运行时，返回最高版本号；没有返回 <c>null</c>。
    ///
    /// <para>
    /// 三处都扫：<c>DOTNET_ROOT</c>（自定义安装）、Program Files（机器级）、
    /// LocalAppData（用户级按用户安装）。都扫不到再查官方安装器写的 sharedfx 键兜底。
    /// </para>
    /// </summary>
    private static string? FindDesktopRuntime()
    {
        var roots = new List<string>();

        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
            roots.Add(Path.Combine(dotnetRoot!, "shared", "Microsoft.WindowsDesktop.App"));

        roots.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "dotnet", "shared", "Microsoft.WindowsDesktop.App"));

        roots.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "dotnet", "shared", "Microsoft.WindowsDesktop.App"));

        foreach (var root in roots)
        {
            var version = HighestVersionIn(root);
            if (version is not null) return version;
        }

        // 兜底：注册表 sharedfx 下每个值名就是一个版本号
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App");

            if (key is not null)
            {
                var found = key.GetValueNames()
                    .Select(name => Version.TryParse(name, out var v) ? v : null)
                    .Where(v => v is not null && v.Major >= MinDesktopMajor)
                    .OrderByDescending(v => v)
                    .FirstOrDefault();

                if (found is not null) return found.ToString();
            }
        }
        catch
        {
            // 读不到注册表不影响结论 —— 前面目录扫描已经覆盖绝大多数安装方式
        }

        return null;
    }

    /// <summary>目录下名为版本号的子目录里，取满足主版本要求的最高一个。</summary>
    private static string? HighestVersionIn(string dir)
    {
        // 目录枚举可能被安全软件 / 磁盘繁忙瞬时打断（表现为「有时说有、有时说没有」）：
        // 枚举抛异常时重试两次，别把一次瞬时 IO 失败当成没装运行时。
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!Directory.Exists(dir)) return null;

                return Directory.EnumerateDirectories(dir)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name) && Version.TryParse(name, out _))
                    .Select(name => Version.Parse(name!))
                    .Where(v => v.Major >= MinDesktopMajor)
                    .OrderByDescending(v => v)
                    .Select(v => v.ToString())
                    .FirstOrDefault();
            }
            catch
            {
                if (attempt < 2)
                {
                    try { System.Threading.Thread.Sleep(80); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("RuntimeProbe", "Shared/Updating/RuntimeProbe.cs:184", __ex); }
                }
            }
        }

        return null;
    }

    // ── Windows App Runtime ──────────────────────────────────

    /// <summary>
    /// 找 Windows App Runtime 的框架包，返回最高版本；不够 <see cref="MinAppRuntime"/> 也算没有。
    /// 当前用户与机器级都查（按用户安装写在 HKCU，系统级写在 HKLM）。
    /// </summary>
    private static string? FindWindowsAppRuntime()
    {
        const string repo =
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        const string prefix = "Microsoft.WindowsAppRuntime.";

        Version? best = null;

        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(repo);
                if (key is null) continue;

                foreach (var name in key.GetSubKeyNames())
                {
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                    var version = ParseAppRuntimeVersion(name, prefix);
                    if (version is null) continue;
                    if (best is null || version > best) best = version;
                }
            }
            catch
            {
                // 某个 hive 读不到就试下一个
            }
        }

        return best is not null && best >= MinAppRuntime ? best.ToString() : null;
    }

    /// <summary>
    /// 从框架包名解析版本。两种写法都要认：
    /// <code>
    /// Microsoft.WindowsAppRuntime.1.4_4000.1309.2056.0_x64__8wekyb3d8bbwe   ← 1.x 时代，版本在第二段
    /// Microsoft.WindowsAppRuntime.2_2.5.1.0_x64__8wekyb3d8bbwe              ← 2.x 时代，版本在第三段
    /// </code>
    /// ⛔ 原来只写死了 <c>StartsWith("…Runtime.2_")</c>：1.x 的包名一个都匹配不上，
    /// 结果「明明装了却判成没装」，瘦包永远下不到（2026-12-13 修）。
    /// </summary>
    private static Version? ParseAppRuntimeVersion(string packageName, string prefix)
    {
        if (packageName.Length <= prefix.Length) return null;

        // ⛔ 用 Substring 而不是 range 索引器（value[..] / value[n..]）：本文件被 net48 的启动壳
        //    链接编译，那里没有 System.Range / System.Index。
        var rest = packageName.Substring(prefix.Length);

        // ⛔ 用 Split(char[], StringSplitOptions)：net48 没有 Split(char, StringSplitOptions) 这个重载。
        var parts = rest.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;

        // 写法 A：第一段就是 <major>.<minor>
        if (parts[0].Contains('.'))
            return Version.TryParse(parts[0], out var direct) ? direct : null;

        // 写法 B：第一段是 <major>，完整版本在第二段
        if (parts.Length > 1 && Version.TryParse(parts[1], out var full))
            return new Version(full.Major, full.Minor);

        // 只有主版本号也能拿来比大小（2 → 2.0，会被 MinAppRuntime 判为不够，安全）
        return int.TryParse(parts[0], out var major) ? new Version(major, 0) : null;
    }

    // ── VC++ 运行库 ──────────────────────────────────────────

    /// <summary>
    /// 有没有 VC++ 2015-2022 x64 运行库。
    ///
    /// <para>
    /// 先看文件（<c>VCRUNTIME140_1.dll</c> 是 2019+ 才有的，能区分"只有老版本"）：
    /// 绿色系统 / 精简系统上注册表键经常不存在，只查键会误判成"没装"。
    /// 文件都在才认，缺一个都算没有 —— 半套 VC++ 一样会让 WinUI 起不来。
    /// </para>
    /// </summary>
    private static bool HasVcRuntime()
    {
        try
        {
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

            if (File.Exists(Path.Combine(system32, "VCRUNTIME140.dll"))
                && File.Exists(Path.Combine(system32, "VCRUNTIME140_1.dll"))
                && File.Exists(Path.Combine(system32, "msvcp140.dll")))
            {
                return true;
            }
        }
        catch
        {
            // System32 读不到（极少见）就走注册表
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64");

            return key?.GetValue("Installed") is int installed && installed == 1;
        }
        catch
        {
            return false;
        }
    }
}
