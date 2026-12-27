using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 全局加速辅助进程宿主（2026-12-26）：主程序以 <c>--proxy-helper --pipe &lt;名称&gt;</c> + runas 启动同一 exe，
/// 只有这个进程是管理员。命名管道由普通权限的主程序建服务端、提权后的辅助进程主动来连
/// （反过来让管理员进程建管道时，普通权限的主程序会被系统拒绝访问）。
/// 连接断开即自动停用并还原 hosts。
/// </summary>
public static class ProxyHelperHost
{
    internal const string DefaultPipeName = "ClassSoftwareHub.ProxyHelper";

    public static int Run(string[] args)
    {
        var pipeName = ReadPipeName(args);
        try
        {
            KillStaleHelpers();
            ProxyAccelerationService.RecoverOnStartup();
            WatchParentProcess(args);

            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            Log("辅助进程已启动，正在连接主程序");
            try
            {
                using var connectCts = new CancellationTokenSource(20_000);
                pipe.ConnectAsync(connectCts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                Log("连接主程序超时");
                return 0;
            }

            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 8192, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true };

            while (true)
            {
                var line = reader.ReadLine();
                if (line is null) break;

                var command = line.Trim().ToLowerInvariant();
                if (command == "start")
                {
                    try
                    {
                        var rules = ProxyRuleCatalog.LoadGithubRules();
                        ProxyAccelerationService.StartAsync(rules).GetAwaiter().GetResult();
                        Reply(writer, true, ProxyAccelerationService.Status, ProxyAccelerationService.LastFailure);
                        Log("全局加速已启动：" + ProxyAccelerationService.Status);
                    }
                    catch (Exception ex)
                    {
                        Log("启动失败：" + Describe(ex));
                        Reply(writer, false, ProxyAccelerationService.Status, Describe(ex));
                    }
                }
                else if (command == "stop")
                {
                    try
                    {
                        ProxyAccelerationService.StopAsync().GetAwaiter().GetResult();
                        Reply(writer, true, ProxyAccelerationService.Status, "");
                        Log("全局加速已停止，hosts 已还原");
                    }
                    catch (Exception ex)
                    {
                        Reply(writer, false, ProxyAccelerationService.Status, Describe(ex));
                    }
                }
                else if (command == "status")
                {
                    Reply(writer, true, ProxyAccelerationService.Status, ProxyAccelerationService.LastFailure);
                }
                else if (command == "exit")
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Log("辅助进程异常：" + Describe(ex));
        }
        finally
        {
            try { ProxyAccelerationService.StopAsync().GetAwaiter().GetResult(); } catch { }
        }
        return 0;
    }

    private static string ReadPipeName(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--pipe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && !string.IsNullOrWhiteSpace(args[i + 1]))
                return args[i + 1];

            if (args[i].StartsWith("--pipe=", StringComparison.OrdinalIgnoreCase))
            {
                var value = args[i]["--pipe=".Length..];
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }
        return DefaultPipeName;
    }

    /// <summary>
    /// 监控主程序存活（2026-12-26）：主程序正常退出、崩溃或被强制结束时，
    /// 辅助进程在一秒内自行停用并还原 hosts，避免全局加速残留。
    /// </summary>
    private static void WatchParentProcess(string[] args)
    {
        var parentPid = 0;
        long parentStart = 0;
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--parent-pid", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length && int.TryParse(args[i + 1], out var pid))
                parentPid = pid;
            else if (string.Equals(args[i], "--parent-start", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length && long.TryParse(args[i + 1], out var start))
                parentStart = start;
        }
        if (parentPid <= 0) return;

        new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(700);
                var parentGone = false;
                try
                {
                    using var parent = Process.GetProcessById(parentPid);
                    parentGone = parent.HasExited
                        || (parentStart > 0 && parent.StartTime.ToBinary() != parentStart);
                }
                catch (ArgumentException)
                {
                    parentGone = true;
                }
                catch (Exception ex)
                {
                    Log("父进程监控异常：" + Describe(ex));
                }

                if (!parentGone) continue;
                Log("主程序已退出，辅助进程自动停用并还原 hosts");
                try { ProxyAccelerationService.StopAsync().GetAwaiter().GetResult(); } catch { }
                Environment.Exit(0);
            }
        })
        { IsBackground = true, Name = "csh-proxy-parent-watch" }.Start();
    }

    /// <summary>结束上一次残留的辅助进程（例如主程序被强制结束、旧实例还挂着），避免多个管理员进程抢 hosts。</summary>
    private static void KillStaleHelpers()
    {
        try
        {
            var self = Environment.ProcessId;
            var exeName = Path.GetFileName(Environment.ProcessPath ?? "ClassSoftwareHub.exe");
            using var searcher = new ManagementObjectSearcher(
                $"SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = '{exeName.Replace("'", "")}'");
            foreach (ManagementObject item in searcher.Get())
            {
                try
                {
                    var pid = Convert.ToInt32(item["ProcessId"]);
                    if (pid == self) continue;
                    var cmd = item["CommandLine"] as string ?? "";
                    if (!cmd.Contains("--proxy-helper", StringComparison.OrdinalIgnoreCase)) continue;

                    using var process = Process.GetProcessById(pid);
                    process.Kill();
                    process.WaitForExit(2000);
                    Log("已结束残留的辅助进程 #" + pid);
                }
                catch { }
            }
        }
        catch { }
    }

    private static void Reply(StreamWriter writer, bool ok, string status, string error)
    {
        var json = JsonSerializer.Serialize(new { ok, status, error });
        try { writer.WriteLine(json); } catch { }
    }

    private static string Describe(Exception ex)
    {
        var text = new StringBuilder();
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (text.Length > 0) text.Append(" → ");
            text.Append(current.Message);
        }
        return text.ToString();
    }

    private static void Log(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassSoftwareHub", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "proxy-helper.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
