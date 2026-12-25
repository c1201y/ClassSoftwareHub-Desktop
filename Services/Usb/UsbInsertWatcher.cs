using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Views;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// 监听 U 盘插入 / 拔出（2026-12-25 二改）：
///   · 插入：等卷挂载稳定、解析出 USB 设备后，在屏幕右下角弹浮窗（<see cref="UsbArrivalFlyoutWindow"/>），
///     展示设备信息与快捷入口；设置开启「查看最近文档」时，随后在后台扫描最近 30 天内的文档并回填浮窗。
///     ⛔ 不抢前台、不自动打开任何文件。
///   · 拔出：把对应设备的浮窗收起来（浮窗自己发起的弹出由浮窗自己收尾）。
/// </summary>
public static class UsbInsertWatcher
{
    private const int SettleDelayMs = 1500;
    private const int MountRetryDelayMs = 800;

    private static bool _attached;

    public static void Attach(TrayIcon tray)
    {
        if (_attached) return;
        _attached = true;
        tray.VolumeChanged += OnVolumeChanged;
        AppLog.Info("usb", "已开始监听 U 盘接入");
    }

    private static void OnVolumeChanged(bool arrived, string[] letters)
    {
        if (letters.Length == 0) return;

        if (!arrived)
        {
            RunOnUi(() => UsbArrivalFlyoutWindow.HideForRemoval(letters));
            return;
        }

        _ = HandleArrivalAsync(letters);
    }

    private static void RunOnUi(Action action)
    {
        var main = App.MainWindow;
        if (main is null) return;

        main.DispatcherQueue.TryEnqueue(() =>
        {
            try { action(); }
            catch (Exception ex) { AppLog.Exception("usb", ex, "分发 U 盘浮窗操作"); }
        });
    }

    private static async Task HandleArrivalAsync(string[] letters)
    {
        // 每台设备各自处理：同时插入两台 U 盘时不能互相取消（否则先到的那台浮窗不会出现）
        var cts = new CancellationTokenSource();
        try
        {
            // 刚插入时盘符可能还没挂好，稍等再查
            await Task.Delay(SettleDelayMs, cts.Token).ConfigureAwait(false);

            var roots = letters.Select(letter => letter + ":\\").ToList();
            UsbDevice? device = null;
            for (var attempt = 0; attempt < 3 && device is null; attempt++)
            {
                device = UsbDeviceService.FindByRoot(roots);
                if (device is null)
                    await Task.Delay(MountRetryDelayMs, cts.Token).ConfigureAwait(false);
            }

            // 不是 USB 存储（读卡器空槽、光驱、虚拟盘等）：不弹浮窗
            if (device is null) return;

            var settings = App.Settings.Current;
            if (!settings.UsbFlyoutEnabled)
            {
                AppLog.Info("usb", $"接入 {device.Name}（{device.LettersText}），已在设置中关闭插入浮窗");
                return;
            }

            var recentEnabled = settings.UsbRecentFilesEnabled;
            AppLog.Info("usb",
                $"接入 {device.Name}（{device.LettersText}），显示浮窗，最近文档{(recentEnabled ? "开启" : "关闭")}");

            RunOnUi(() =>
            {
                UsbArrivalFlyoutWindow.Show(device, recentEnabled);
                UsbPortReminder.Show();
            });

            if (!recentEnabled) return;

            var minModified = DateTime.Now - UsbRecentFiles.Window;
            List<UsbRecentFile> files;
            try
            {
                files = UsbRecentFiles.Scan(
                    device.Volumes.Select(v => v.RootPath).ToList(),
                    minModified,
                    UsbRecentFiles.MaxItems,
                    cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                AppLog.Exception("usb", ex, $"扫描「{device.Name}」最近文档");
                files = new List<UsbRecentFile>();
            }

            AppLog.Info("usb", $"「{device.Name}」最近文档 {files.Count} 个");
            RunOnUi(() => UsbArrivalFlyoutWindow.SetFiles(device, files));
        }
        catch (OperationCanceledException)
        {
            // 又插入了一台设备，由后到的那次接管
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "处理 U 盘接入");
        }
    }
}
