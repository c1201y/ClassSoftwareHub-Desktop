using System;
using System.Linq;

namespace ClassSoftwareHub.Desktop;

/// <summary>
/// 自定义入口（2026-12-26）：带 <c>--proxy-helper</c> 启动时只跑全局加速辅助进程，
/// 不初始化 WinUI、不碰单实例互斥量；其余情况走 WinUI 正常启动。
/// 辅助进程由主程序以 <c>runas</c> 单独提权启动，主程序本身仍是普通权限。
/// </summary>
public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--recover-local-proxy")
        {
            try { Services.LocalProxy.ProxyAccelerationService.RecoverOnStartup(); return 0; }
            catch (Exception) { return 1; }
        }
        if (args.Any(a => string.Equals(a, "--proxy-helper", StringComparison.OrdinalIgnoreCase)))
            return Services.LocalProxy.ProxyHelperHost.Run(args);

        // 启动画面是独立窗口，必须在 WinUI 初始化之前秒出；主窗口随后在背后预加载（2026-12-26）
        Services.LaunchSplash.TryStart(args);
        try
        {
            XamlGeneratedProgram.XamlGeneratedMain();
        }
        finally
        {
            // 兜底：不论正常退出还是异常收尾，都把 GitHub 加速关掉并复位状态
            try { Services.LocalProxy.LocalProxyService.Shutdown(); } catch { }
            Services.LaunchSplash.Dismiss();
        }
        return 0;
    }
}
