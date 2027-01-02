// QrFileShareServer 的链接校验无需日志目录、真实设备或网络监听。只链接产品类的纯检查入口。
namespace ClassSoftwareHub.Desktop.Core;

internal static class AppLog
{
    public static void Warn(string module, string message) { }
    public static void Swallow(string module, string site, Exception ex) { }
}
