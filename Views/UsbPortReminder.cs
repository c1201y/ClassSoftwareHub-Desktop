using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services.Usb;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// U 盘防撞提醒的协调入口（2026-12-26 加）：插入 U 盘时，在设置选定的 USB 接口位置播放流光，
/// 并弹出带图的防撞提醒卡片；提醒被关闭或自动收起时一并停掉流光。
/// </summary>
public static class UsbPortReminder
{
    private static UsbPortWarningWindow? _tip;

    public static void Show()
    {
        try
        {
            var dq = App.MainWindow?.DispatcherQueue;
            if (dq is null) return;
            if (!dq.HasThreadAccess)
            {
                dq.TryEnqueue(Show);
                return;
            }

            if (!App.Settings.Current.UsbPortReminderEnabled) return;

            var loc = UsbPortPositions.Parse(App.Settings.Current.UsbPortPosition);

            // 先定位提醒窗，再建流光层：流光最后置顶，位于提醒窗之上（2026-12-26）
            _tip ??= new UsbPortWarningWindow();
            _tip.ShowAt(loc.Edge, loc.Ratio);
            UsbPortGlowOverlay.Show(loc.Edge, loc.Ratio);
        }
        catch (Exception ex)
        {
            AppLog.Exception("usb", ex, "显示 U 盘防撞提醒");
        }
    }

    /// <summary>设置里的「端口防撞提醒」开关切换时调用：关掉时立刻掐掉正在播放的提醒与流光。</summary>
    public static void ApplyEnabled(bool enabled)
    {
        if (!enabled) Dismiss();
    }

    public static bool IsTipWindow(IntPtr hwnd)
    {
        try { return _tip is not null && _tip.Hwnd == hwnd; }
        catch { return false; }
    }

    public static void Dismiss()
    {
        try { UsbPortGlowOverlay.Dismiss(); } catch { }
        try { _tip?.Dismiss(); } catch { }
    }

    public static void CloseForExit()
    {
        try { UsbPortGlowOverlay.Dismiss(); } catch { }
        try { _tip?.CloseForExit(); } catch { }
        _tip = null;
    }
}
