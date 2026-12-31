using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 主程序侧的全局加速控制客户端（2026-12-26）：普通权限主程序建立命名管道服务端，
/// 用 runas 启动一次辅助进程（UAC），由提权后的辅助进程主动连回来；
/// 之后收发 start/stop/status/exit。主程序退出时关闭管道，辅助进程会自动还原 hosts 并退出。
/// </summary>
public static class ProxyHelperClient
{
    private const int ConnectTimeoutMs = 60_000;
    private const int ExitTimeoutMs = 3_000;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static NamedPipeServerStream? _pipe;
    private static StreamReader? _reader;
    private static StreamWriter? _writer;

    public static bool IsRunning { get; private set; }
    public static string Status { get; private set; } = "";
    public static string LastError { get; private set; } = "";

    /// <summary>启动（或确认已在运行的）全局加速，需要时弹一次 UAC。返回 false 时原因在 LastError。</summary>
    public static async Task<bool> StartAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            LastError = "";
            if (!await EnsureConnectedAsync().ConfigureAwait(true))
                return false;

            var reply = await SendAsync("start", timeLimitMs: 30_000).ConfigureAwait(true);
            if (reply is null)
            {
                LastError = "全局加速进程未响应。";
                ClosePipe();
                IsRunning = false;
                return false;
            }

            using var doc = JsonDocument.Parse(reply);
            var root = doc.RootElement;
            var ok = root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            Status = root.TryGetProperty("status", out var statusProp) ? statusProp.GetString() ?? "" : "";
            if (!ok)
            {
                LastError = root.TryGetProperty("error", out var errProp) ? errProp.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(LastError)) LastError = "全局加速启动失败。";
                IsRunning = false;
                LocalProxyLog.Warn("全局加速启动失败：" + LastError);
                AppLog.Warn("local-proxy", "全局加速启动失败：" + LastError);
                // 辅助进程保持运行，方便用户修正环境（如端口占用）后重试；连接断了下次会重新拉起。
                return false;
            }

            IsRunning = true;
            LastError = "";
            LocalProxyLog.Info(Status);
            AppLog.Info("local-proxy", "全局加速已启动｜" + Status);
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppLog.Warn("local-proxy", "启动全局加速失败：" + ex.Message);
            return false;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>停止全局加速并让辅助进程退出（还原 hosts、停监听）。</summary>
    public static async Task StopAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_writer is not null)
            {
                LastError = "";
                try
                {
                    using var reply = JsonDocument.Parse(await SendAsync("stop", timeLimitMs: 5_000).ConfigureAwait(true) ?? "{}");
                    if (!reply.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                        LastError = "未能确认 hosts 和证书已恢复，请重启应用后重试。";
                }
                catch (Exception ex) { LastError = "网络恢复未确认：" + ex.Message; }
                if (LastError.Length != 0) LocalProxyLog.Warn(LastError);
                try { _writer.WriteLine("exit"); } catch { }
            }
            ClosePipe();
            if (IsRunning)
            {
                IsRunning = false;
                if (LastError.Length == 0) LocalProxyLog.Info("全局加速已停止");
                if (LastError.Length == 0) AppLog.Info("local-proxy", "全局加速已停止");
            }
            Status = "";
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>进程退出时同步收尾：发 exit 后关管道，辅助进程会自己停用并还原 hosts。</summary>
    public static void ShutdownSync()
    {
        try
        {
            var writer = _writer;
            if (writer is not null)
            {
                writer.WriteLine("exit");
            }
        }
        catch { }
        ClosePipe();
        IsRunning = false;
    }

    private static async Task<bool> EnsureConnectedAsync()
    {
        if (_pipe is { IsConnected: true } && _writer is not null && _reader is not null)
            return true;

        ClosePipe();

        // 管道服务端由普通权限的主程序来建；辅助进程提权后主动来连（见 ProxyHelperHost 注释）。
        var pipeName = ProxyHelperHost.DefaultPipeName + "." + Environment.ProcessId + "." + Random.Shared.Next(1000, 9999);
        NamedPipeServerStream server;
        try
        {
            server = new NamedPipeServerStream(
                pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }
        catch (Exception ex)
        {
            LastError = "无法建立全局加速连接：" + ex.Message;
            return false;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            exe = Environment.GetCommandLineArgs()[0];

        try
        {
            // 带上主程序 PID 与启动时刻：辅助进程据此监控主程序存活，主程序无论怎么退出都能自行停用并还原 hosts
            var parentStart = Process.GetCurrentProcess().StartTime.ToBinary();
            var psi = new ProcessStartInfo(
                exe, $"--proxy-helper --pipe {pipeName} --parent-pid {Environment.ProcessId} --parent-start {parentStart}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            server.Dispose();
            LastError = "已取消系统授权，全局加速未启用。";
            LocalProxyLog.Warn(LastError);
            return false;
        }
        catch (Exception ex)
        {
            server.Dispose();
            LastError = "无法启动全局加速进程：" + ex.Message;
            LocalProxyLog.Warn(LastError);
            return false;
        }

        try
        {
            using var cts = new CancellationTokenSource(ConnectTimeoutMs);
            await server.WaitForConnectionAsync(cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            server.Dispose();
            LastError = "等待全局加速进程启动超时。";
            LocalProxyLog.Warn(LastError);
            return false;
        }
        catch (Exception ex)
        {
            server.Dispose();
            LastError = "全局加速进程连接失败：" + ex.Message;
            LocalProxyLog.Warn(LastError);
            return false;
        }

        _pipe = server;
        _reader = new StreamReader(server, new UTF8Encoding(false), false, 8192, leaveOpen: true);
        _writer = new StreamWriter(server, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true };
        return true;
    }

    private static async Task<string?> SendAsync(string command, int timeLimitMs)
    {
        var writer = _writer;
        var reader = _reader;
        if (writer is null || reader is null) return null;

        await writer.WriteLineAsync(command).ConfigureAwait(true);
        var read = reader.ReadLineAsync();
        var winner = await Task.WhenAny(read, Task.Delay(timeLimitMs)).ConfigureAwait(true);
        return winner == read ? await read.ConfigureAwait(true) : null;
    }

    private static void ClosePipe()
    {
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _writer = null;
        _reader = null;
        _pipe = null;
    }
}
