using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 进程级崩溃现场记录（2026-12-19，v1.3 清单 04）。
///
/// <para>
/// 跟普通异常日志的区别：崩溃只发生一次、进程马上要没了，所以这里必须
/// <b>同步写入</b> <c>crash.log</c>（<see cref="AppLog.Exception"/> 内部就是同步锁 + 追加），
/// 并带上排障第一眼要看的版本 / 构建号 / 系统 / 进程 / 是否挂调试器 / 命令行。
/// </para>
/// <para>
/// ⛔ 记录函数自身绝不能抛：调用它的时候运行时已经准备终止进程，再抛只会丢掉日志。
/// </para>
/// </summary>
public static class CrashReporter
{
    /// <summary>记录一次导致进程终止的未处理异常。</summary>
    public static void Record(string kind, Exception ex, string? extra = null)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append(kind);
            if (!string.IsNullOrWhiteSpace(extra)) sb.Append('｜').Append(extra);
            try { sb.Append("｜版本 ").Append(ShellConfig.ShellVersion); } catch { /* 缺版本号不影响记录 */ }
            try { sb.Append("｜构建 ").Append(BuildIdentity.BuildId); } catch { /* 取构建号失败不影响记录 */ }
            try
            {
                sb.Append("｜系统 ").Append(Environment.OSVersion.VersionString)
                  .Append(" (").Append(RuntimeInformation.OSArchitecture).Append(')')
                  .Append(Environment.Is64BitProcess ? " 64位进程" : " 32位进程");
            }
            catch { /* 取系统信息失败不影响记录 */ }
            try
            {
                sb.Append("｜进程 ").Append(Environment.ProcessId)
                  .Append("｜调试器 ").Append(Debugger.IsAttached ? "是" : "否");
            }
            catch { /* 取进程信息失败不影响记录 */ }
            try
            {
                var cmd = Environment.CommandLine;
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    if (cmd.Length > 600) cmd = cmd[..600] + "…";
                    sb.Append("｜命令行 ").Append(cmd);
                }
            }
            catch { /* 取命令行失败不影响记录 */ }

            AppLog.Exception("crash", ex, sb.ToString());
        }
        catch { /* 崩溃记录本身不能再抛 */ }
    }

    /// <summary>记录一次非异常对象引发的进程级未处理事件（极少见，运行时直接传入了非 Exception 对象）。</summary>
    public static void RecordRaw(string kind, string detail)
    {
        try
        {
            AppLog.Error("crash",
                $"{kind}｜{detail}｜版本 {ShellConfig.ShellVersion}｜系统 {Environment.OSVersion.VersionString}"
                + $"，进程 {Environment.ProcessId}");
        }
        catch { /* 崩溃记录本身不能再抛 */ }
    }
}
