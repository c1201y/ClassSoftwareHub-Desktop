using System;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 「GitHub 本地加速」的启停、加速模式与系统代理接管入口（v1.3 开发清单 06，2026-12-26 改多模式）。
/// 跟着「Mercury 前瞻功能 → 本地反代」（设置里保留原名）开关走；页面与导航项在开关关闭时整体隐藏。
/// </summary>
public static class LocalProxyService
{
    private static readonly object Gate = new();
    private static LocalProxyServer? _server;

    /// <summary>加速模式只在本次运行内有效（2026-12-26）：不跨启动保留，避免下次启动自动弹 UAC。</summary>
    private static string _sessionMode = LocalProxyModes.Software;

    public static bool IsRunning
    {
        get { lock (Gate) return _server?.IsRunning == true; }
    }

    /// <summary>当前监听端口；未运行时为 0（设置页状态卡展示用）。</summary>
    public static int Port
    {
        get { lock (Gate) return _server?.IsRunning == true ? _server.Port : 0; }
    }

    /// <summary>最近一次启动失败的原因；启动成功或未尝试时为空。</summary>
    public static string LastFailureReason { get; private set; } = "";

    /// <summary>全局加速接管系统代理失败的原因（启动失败 / 未装证书 / 已有别的代理脚本）。</summary>
    public static string SystemProxyError { get; private set; } = "";

    /// <summary>
    /// 加速是否处于启用状态：前瞻功能开关打开（页面可见）且页面总开关（<see cref="SettingsStore.LocalProxyEnabled"/>）也打开。
    /// </summary>
    public static bool IsEnabled =>
        FeatureGate.IsEnabled(FeatureGateKeys.LocalProxy) && App.Settings.Current.LocalProxyEnabled;

    /// <summary>当前加速模式：software（默认）/ global，仅本次运行有效。</summary>
    public static string Mode => _sessionMode;

    public static bool IsGlobalMode => Mode == LocalProxyModes.Global;

    /// <summary>全局加速（管理员辅助进程）当前是否运行并接管 GitHub 域名。</summary>
    public static bool IsSystemProxyActive => ProxyHelperClient.IsRunning;

    /// <summary>把原始 GitHub 地址包成本地反代入口；没开/没跑/不在白名单返回 null（调用方回落直连）。</summary>
    public static string? BuildUrl(string origin)
    {
        LocalProxyServer? server;
        lock (Gate) server = _server;
        if (server is null || !server.IsRunning || server.Token.Length == 0) return null;
        if (!LocalProxyPolicy.IsAllowedTarget(origin)) return null;
        return $"{server.Address}{server.Token}/{LocalProxyPolicy.FetchSegment}?url={Uri.EscapeDataString(origin)}";
    }

    /// <summary>切换加速模式并立即生效（页面在调用前负责把全局模式所需的本地证书装好）。</summary>
    public static void SetMode(string mode)
    {
        var normalized = LocalProxyModes.Normalize(mode);
        var changed = !string.Equals(Mode, normalized, StringComparison.Ordinal);
        if (changed)
        {
            _sessionMode = normalized;
            AppLog.Info("local-proxy", "加速模式切换为：" + LocalProxyModes.DisplayName(normalized));
            LocalProxyLog.Info("加速模式：" + LocalProxyModes.DisplayName(normalized));
        }
        lock (Gate)
        {
            ApplySystemProxyStateLocked();
        }
    }

    /// <summary>重新按当前模式接管 / 还原系统代理（开关变化或启动完成后调一次）。</summary>
    public static void ReapplySystemProxy()
    {
        lock (Gate)
        {
            ApplySystemProxyStateLocked();
        }
    }

    /// <summary>
    /// 冷启动兜底（2026-12-26）：无论上次是正常退出、崩溃还是强制结束，
    /// 本次启动都把加速开关与模式复位为关闭 / 软件加速，绝不按存档自动拉起提权辅助进程弹 UAC。
    /// </summary>
    public static void ResetOnStartup()
    {
        _sessionMode = LocalProxyModes.Software;
        PersistOffState();
        Stop();
    }

    /// <summary>把加速关闭状态落盘；已是关闭状态时直接跳过，重复调用安全。</summary>
    private static void PersistOffState()
    {
        var current = App.Settings.Current;
        if (!current.LocalProxyEnabled
            && string.Equals(current.LocalProxyMode, LocalProxyModes.Software, StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            current.LocalProxyEnabled = false;
            current.LocalProxyMode = LocalProxyModes.Software;
            App.Settings.Save();
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", "复位加速状态失败：" + ex.Message);
        }
    }

    public static void StartIfEnabled(bool startGlobalHelper = true)
    {
        LocalProxySystemProxy.CleanupStaleOnStartup();
        if (IsEnabled)
        {
            Start();
            if (startGlobalHelper && IsGlobalMode) _ = ProxyHelperClient.StartAsync();
        }
        else
        {
            Stop();
        }
    }

    /// <summary>开关变了之后调一次：开了就起，关了就把端口放掉。</summary>
    public static void Sync() => StartIfEnabled();

    public static bool Start()
    {
        lock (Gate)
        {
            if (_server is { IsRunning: true })
            {
                ApplySystemProxyStateLocked();
                return true;
            }

            var server = new LocalProxyServer();
            if (!server.Start(out var reason))
            {
                LastFailureReason = reason;
                AppLog.Warn("local-proxy", "本地反代启动失败，回落直连：" + reason);
                LocalProxyLog.Error("加速服务启动失败：" + reason);
                return false;
            }

            LastFailureReason = "";
            _server = server;
            LocalProxyRoute.Wrap = BuildUrl;   // 共享层（公告 / 清单 / 下载 / 更新包）从这里进反代
            AppLog.Info("local-proxy", "本地反代已启动｜" + server.Address);
            LocalProxyLog.Info($"加速服务已启动 · 127.0.0.1:{server.Port} · {LocalProxyModes.DisplayName(Mode)}");
            ApplySystemProxyStateLocked();
            return true;
        }
    }

    public static void Stop()
    {
        ProxyHelperClient.ShutdownSync();
        lock (Gate)
        {
            LocalProxySystemProxy.Disable();
            SystemProxyError = "";
            if (_server is null) return;
            try { _server.Stop(); } catch { }
            _server = null;
            LocalProxyRoute.Wrap = null;
            LocalProxyLog.Info("加速服务已停止");
            SaveAndResetMetricsLocked();
            AppLog.Info("local-proxy", "本地反代已停止");
        }
    }

    /// <summary>
    /// 进程退出时调一次：关掉全局加速辅助进程、还原系统代理、停服务释放端口，
    /// 并把加速开关与模式复位为关闭 / 软件加速，确保下次启动不会自动启动或弹 UAC。
    /// </summary>
    public static void Shutdown()
    {
        ProxyHelperClient.ShutdownSync();
        _sessionMode = LocalProxyModes.Software;
        PersistOffState();
        lock (Gate)
        {
            LocalProxySystemProxy.Disable();
            SystemProxyError = "";
            if (_server is null) return;
            try { _server.Stop(); } catch { }
            _server = null;
            LocalProxyRoute.Wrap = null;
            SaveAndResetMetricsLocked();
            AppLog.Info("local-proxy", "本地反代已停止（退出）");
        }
    }

    private static void ApplySystemProxyStateLocked()
    {
        // 2026-12-26 起全局加速改走单独提权的辅助进程（hosts + 本机 80/443 反向代理），
        // 不再写系统 PAC；这里只负责清掉旧版本可能留下的自动代理脚本。
        if (LocalProxySystemProxy.IsApplied)
            LocalProxySystemProxy.Disable();
        SystemProxyError = "";
    }

    /// <summary>停服务前把计数落盘到本机数据目录并记一份文本导出，再清空内存计数（清单 11）。</summary>
    private static void SaveAndResetMetricsLocked()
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
