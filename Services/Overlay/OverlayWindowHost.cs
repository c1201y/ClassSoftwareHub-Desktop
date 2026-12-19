using System;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>
/// 浮层窗口壳层（2026-12-19，v1.3 开发清单 02）。
/// 侧栏、灵动岛、悬浮按钮三个入口共用同一套窗口规格：
/// 无边框无标题栏、不可缩放、始终置顶、不在任务栏与切换器出现，并登记置顶守卫（关闭时自动摘除）。
/// </summary>
public static class OverlayWindowHost
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    /// <summary>
    /// 把窗口配置成浮层窗口并接入置顶守卫。
    /// 返回 <see cref="AppWindow"/>；配置失败时返回 null 并记录日志，不抛出。
    /// </summary>
    public static AppWindow? Attach(Window window)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            appWindow.IsShownInSwitchers = false;

            if (appWindow.Presenter is OverlappedPresenter p)
            {
                p.SetBorderAndTitleBar(false, false);
                p.IsResizable = false;
                p.IsMaximizable = false;
                p.IsMinimizable = false;
                p.IsAlwaysOnTop = true;
            }

            var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex | WsExToolWindow));

            // 浮层必须始终置顶，并登记到守卫：窗口销毁时摘除，避免守卫往已销毁的句柄发消息。
            TopmostGuard.Apply(App.Settings.Current.TopmostGuardMode);
            TopmostGuard.Track(hwnd);
            window.Closed += (_, _) => TopmostGuard.Untrack(hwnd);

            return appWindow;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("overlay", "浮层窗口配置失败：" + ex.Message);
            return null;
        }
    }
}
