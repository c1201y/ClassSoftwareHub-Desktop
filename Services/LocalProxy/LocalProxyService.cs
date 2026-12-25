using System;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>本地反代的启停与入口（v1.3 开发清单 06）。跟着「Mercury 前瞻功能 → 本地反代」开关走。</summary>
public static class LocalProxyService
{
    private static readonly object Gate = new();
    private static LocalProxyServer? _server;

    public static bool IsRunning
    {
        get { lock (Gate) return _server?.IsRunning == true; }
    }

    /// <summary>把原始 GitHub 地址包成本地反代入口；没开/没跑/不在白名单返回 null（调用方回落直连）。</summary>
    public static string? BuildUrl(string origin)
    {
        LocalProxyServer? server;
        lock (Gate) server = _server;
        if (server is null || !server.IsRunning || server.Token.Length == 0) return null;
        if (!LocalProxyPolicy.IsAllowedTarget(origin)) return null;
        return $"{server.Address}{server.Token}/{LocalProxyPolicy.FetchSegment}?url={Uri.EscapeDataString(origin)}";
    }

    public static void StartIfEnabled()
    {
        if (FeatureGate.IsEnabled(FeatureGateKeys.LocalProxy)) Start();
        else Stop();
    }

    /// <summary>开关变了之后调一次：开了就起，关了就把端口放掉。</summary>
    public static void Sync() => StartIfEnabled();

    public static bool Start()
    {
        lock (Gate)
        {
            if (_server is { IsRunning: true }) return true;

            var server = new LocalProxyServer();
            if (!server.Start(out var reason))
            {
                AppLog.Warn("local-proxy", "本地反代启动失败，回落直连：" + reason);
                return false;
            }

            _server = server;
            LocalProxyRoute.Wrap = BuildUrl;   // 共享层（公告 / 清单 / 下载 / 更新包）从这里进反代
            AppLog.Info("local-proxy", "本地反代已启动｜" + server.Address);
            return true;
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            if (_server is null) return;
            try { _server.Stop(); } catch { }
            _server = null;
            LocalProxyRoute.Wrap = null;
            SaveAndResetMetrics();
            AppLog.Info("local-proxy", "本地反代已停止");
        }
    }

    /// <summary>进程退出时调一次：指标快照落盘（清单 11）再停服务释放端口（清单 06）。</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            if (_server is null) return;
            try { _server.Stop(); } catch { }
            _server = null;
            LocalProxyRoute.Wrap = null;
            SaveAndResetMetrics();
            AppLog.Info("local-proxy", "本地反代已停止（退出）");
        }
    }

    /// <summary>停服务前把计数落盘到本机数据目录并记一份文本导出，再清空内存计数（清单 11）。</summary>
    private static void SaveAndResetMetrics()
    {
        try
        {
            var metrics = LocalProxyMetrics.Current;
            var path = metrics.SaveSnapshot();
            AppLog.Info("local-proxy", "指标快照：" + (path ?? "写盘失败"));
            AppLog.Info("local-proxy", metrics.Export().TrimEnd());
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", "指标导出失败：" + ex.Message);
        }
        LocalProxyMetrics.Current.Reset();
    }
}