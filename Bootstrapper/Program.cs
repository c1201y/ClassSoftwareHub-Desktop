using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ClassSoftwareHub.Shared.Updating;

namespace ClassSoftwareHub.Bootstrapper;

/// <summary>
/// 启动壳：主程序之前的一道闸（表2-5，2026-12-13）。
///
/// <para>
/// 为什么需要它：现在发的「瘦包」不含运行时，靠机器上已装的 .NET 桌面运行时 / VC++ 运行库。
/// 缺任何一样，双击主程序得到的是 apphost 的英文报错（"You must install .NET Desktop Runtime"），
/// 用户看不懂，只会认为「软件坏了」。壳跑在 .NET 之前，能用中文说清缺什么。
/// </para>
/// <para>
/// 缺运行库时的处置顺序（2026-12-13 补）：<b>先用本地缓存的旧版安装包回滚</b> ——
/// 那台机器上旧版本本来能跑，装回去立刻可用；本地没有缓存就如实说明"无法自动重装"，
/// ⛔ 不从网络下载安装包。回滚同时记一笔"该版本在本机跑不起来"，桌面版检查更新时会跳过它，
/// 否则下一个更新周期又会把同一个坏包装回来。
/// </para>
/// <para>
/// ⛔ 壳只做转发：检测通过就启动主程序然后自己退出，不常驻、不接管单实例、不碰更新。
/// 常驻会让「任务管理器里出现两个 CSH」成为新的困惑来源。
/// </para>
/// </summary>
internal static class Program
{
    /// <summary>主程序文件名。⛔ 与 .iss 的 [Files] / 快捷方式必须一致。</summary>
    private const string AppExe = "ClassSoftwareHub.exe";

    private const string ReleasesUrl = "https://github.com/c1201y/ClassSoftwareHub-Desktop/releases/latest";

    private const string Caption = "ClassSoftwareHub";

    [STAThread]
    private static int Main(string[] args)
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory;
        var appPath = Path.Combine(dir, AppExe);

        // 主程序都没了（更新中断、被杀软隔离）就别再谈运行库
        if (!File.Exists(appPath))
        {
            MessageBox.Show(
                "找不到主程序 " + AppExe + "。" + Environment.NewLine + Environment.NewLine +
                "安装可能没有完成，或者文件被安全软件隔离了。" + Environment.NewLine +
                "重新运行安装包可以修复。",
                Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        // 完整包是自包含发布：.NET 与 Windows App SDK 都随包放在应用目录里（coreclr.dll 等在），
        // 本来就不依赖机器上装没装全局运行时。必须先于 RuntimeProbe 放行 —— 否则没装全局 .NET 10
        // 的电脑用完整包装完，[Run] 调起本壳时会被下面那套系统探测拦下，误报「缺少 .NET 10」
        // （2026-12-17：部分电脑复现，实际完整包自带运行时）。
        if (IsSelfContainedInstall(dir))
            return Launch(appPath, args);

        RuntimeReport report;
        try
        {
            // 启动壳查 .NET 桌面运行时、ASP.NET Core 运行时与 VC++ 三项（2026-12-24 定，12-27 补 ASP.NET Core）：
            // Windows App Runtime 不在这里拦 —— 按包仓库扫注册表在部分机器误报，
            // 会把本来能跑的自包含完整包也挡在门外。瘦包够不够 Windows App Runtime 改由
            // 更新器选包（SlimPackageGate）与安装器前置检查把关。
            report = RuntimeProbe.Check(includeAppRuntime: false);
        }
        catch (Exception)
        {
            // 检测本身炸了不该拦住用户：放行，让主程序自己去撞
            return Launch(appPath, args);
        }

        if (report.Ready) return Launch(appPath, args);

        ShowMissingRuntime(report, InstalledVersion(appPath));
        return 1;
    }

    /// <summary>
    /// 当前安装目录是不是自带运行时的完整包（自包含发布）。
    /// 用三个关键运行时文件同时存在来判断，避免把混装残留的单个文件当成完整包。
    /// </summary>
    private static bool IsSelfContainedInstall(string dir)
    {
        try
        {
            return File.Exists(Path.Combine(dir, "coreclr.dll"))
                && File.Exists(Path.Combine(dir, "hostfxr.dll"))
                && File.Exists(Path.Combine(dir, "hostpolicy.dll"));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>当前装着的版本号（取自 exe 的产品版本＝InformationalVersion）。取不到就当空。</summary>
    private static string InstalledVersion(string appPath)
    {
        try
        {
            var text = FileVersionInfo.GetVersionInfo(appPath).ProductVersion ?? "";
            var plus = text.IndexOf('+');            // 带构建号时只取版本部分
            if (plus > 0) text = text.Substring(0, plus);
            return text.Trim();
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// 缺运行库时的全部处置：能回滚就问一句，不能回滚就说明白（⛔ 不联网拉包）。
    /// </summary>
    private static void ShowMissingRuntime(RuntimeReport report, string currentVersion)
    {
        var missing = new StringBuilder();
        foreach (var part in report.Missing.Split(new[] { '、' }, StringSplitOptions.RemoveEmptyEntries))
        {
            missing.Append("　· ").Append(part).Append(Environment.NewLine);
        }

        var head =
            "这台电脑缺少运行 ClassSoftwareHub 所需的组件，程序没法启动。" + Environment.NewLine +
            Environment.NewLine +
            "缺少：" + Environment.NewLine + missing;

        RollbackCandidate? candidate;
        try
        {
            candidate = RollbackCache.Find(currentVersion);
        }
        catch (Exception)
        {
            candidate = null;
        }

        if (candidate is not null)
        {
            var note = candidate.Verified ? "校验通过" : "未校验";
            var text = head +
                Environment.NewLine +
                "本地还留着上一个版本的安装包，可以直接装回去：" + Environment.NewLine +
                "　· 版本 " + candidate.Version + "（" + candidate.SizeText + "，" + note + "）" + Environment.NewLine +
                Environment.NewLine +
                "要现在回滚安装吗？装完会自动打开软件，装好运行库之后仍可再升级。";

            var pick = MessageBox.Show(
                text, Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1);

            if (pick != DialogResult.Yes)
            {
                MessageBox.Show(
                    "已取消回滚。程序仍然是坏的，但文件没有被改动 —— 想装回去随时可以再打开它。",
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            RollbackCache.WriteBlockMarker(currentVersion, "缺少运行库，已回滚");

            if (RollbackCache.Launch(candidate, out var error)) return;

            MessageBox.Show(
                "回滚安装没能启动：" + error + Environment.NewLine + Environment.NewLine +
                "可以手动运行这个文件：" + Environment.NewLine + candidate.FullPath,
                Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var none =
            head +
            Environment.NewLine +
            "本地没有留着可用的旧版本安装包，无法自动重装。" + Environment.NewLine +
            "本程序不会从网络下载安装包。" + Environment.NewLine +
            Environment.NewLine +
            "请用「含运行时」的完整安装包重新安装，装好之后就能直接使用。" + Environment.NewLine +
            Environment.NewLine +
            "现在手动打开下载页？";

        var choice = MessageBox.Show(
            none, Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Error,
            MessageBoxDefaultButton.Button1);

        if (choice == DialogResult.Yes) OpenUrl(ReleasesUrl);
    }

    /// <summary>
    /// 拉起主程序。⛔ net48 没有 <c>ArgumentList</c>，只能自己拼引号。
    /// 启动后壳立刻退出，不等待 —— 否则进程树里会多挂一个壳，任务管理器看起来像开了两份。
    /// </summary>
    private static int Launch(string appPath, string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(appPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(appPath) ?? AppDomain.CurrentDomain.BaseDirectory,
                Arguments = BuildArguments(args),
            };

            Process.Start(start);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "启动失败：" + ex.Message + Environment.NewLine + Environment.NewLine +
                "可以试着重装一次，或直接运行安装目录里的 " + AppExe + "。",
                Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 3;
        }
    }

    /// <summary>把参数拼成命令行；含空格或引号的按 Windows 规则加引号。</summary>
    private static string BuildArguments(string[] args)
    {
        if (args is null || args.Length == 0) return "";

        var sb = new StringBuilder();

        foreach (var arg in args)
        {
            if (arg is null) continue;
            if (sb.Length > 0) sb.Append(' ');

            if (arg.Length == 0 || arg.IndexOf(' ') >= 0 || arg.IndexOf('"') >= 0 || arg.IndexOf('\t') >= 0)
            {
                sb.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            }
            else
            {
                sb.Append(arg);
            }
        }

        return sb.ToString();
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器不算错误：用户自己也能搜到
        }
    }
}
