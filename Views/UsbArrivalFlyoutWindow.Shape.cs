using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Usb;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Views;

public sealed partial class UsbArrivalFlyoutWindow
{
    private void ApplyRect(RectInt32 rect)
    {
        _currentRect = rect;
        _ = SetWindowPos(_chrome.Hwnd, HwndTop, rect.X, rect.Y, rect.Width, rect.Height,
            SwpNoZOrder | SwpNoActivate);
    }

    private void BringToFrontNoActivate()
    {
        try
        {
            _ = SetWindowPos(_chrome.Hwnd, HwndTop, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:BringToFrontNoActivate", ex);
        }
    }

    private void SetTopmost(bool topmost)
    {
        try
        {
            _ = SetWindowPos(_chrome.Hwnd, topmost ? HwndTopmost : HwndNotTopmost,
                0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SetTopmost", ex);
        }
    }

    // ── 窗口形状 ──────────────────────────────────────────────────────────

    private void ApplyExpandedShape()
    {
        try
        {
            WindowChrome.ClearRoundRegion(_chrome.Hwnd);
            WindowChrome.SetRounded(_chrome.Hwnd, true);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyExpandedShape", ex);
        }
    }

    private void ApplyRegion(IntPtr rgn)
    {
        if (rgn == IntPtr.Zero) return;
        try
        {
            if (SetWindowRgn(_chrome.Hwnd, rgn, true) == 0)
            {
                DeleteObject(rgn);
                AppLog.Warn("usb", "设置 U 盘浮窗区域失败");
            }
        }
        catch (Exception ex)
        {
            DeleteObject(rgn);
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyRegion", ex);
        }
    }

    /// <summary>气泡形状：贴边一侧平直，朝屏幕内一侧为半圆（D 形）。坐标是窗口内局部坐标。</summary>
    private void ApplyBubbleShape()
    {
        try
        {
            var local = LocalBubbleRect();
            if (local.Width <= 0 || local.Height <= 0) return;

            // Win11 上 DWM 自带的 8px 圆角做不出半圆凹凸，先关掉它，再用窗口区域裁剪
            WindowChrome.SetRounded(_chrome.Hwnd, false);
            var rgn = BuildBubbleRegion(local.X, local.Y, local.Width, local.Height, _bubbleEdge);
            if (rgn == IntPtr.Zero) return;
            ApplyRegion(rgn);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:ApplyBubbleShape", ex);
        }
    }

    private static IntPtr BuildBubbleRegion(int left, int top, int w, int h, string edge)
    {
        // 整圆（圆角椭圆 = 整窗宽高）+ 贴边半幅实心矩形合并 → 贴边侧平直、另一侧整半圆
        var full = CreateRoundRectRgn(left, top, left + w + 1, top + h + 1, w + 1, h + 1);
        if (full == IntPtr.Zero) return IntPtr.Zero;

        var flat = edge switch
        {
            "left" => CreateRectRgn(left, top, left + w / 2 + 1, top + h + 1),
            "top" => CreateRectRgn(left, top, left + w + 1, top + h / 2 + 1),
            "bottom" => CreateRectRgn(left, top + h / 2, left + w + 1, top + h + 1),
            _ => CreateRectRgn(left + w / 2, top, left + w + 1, top + h + 1),
        };
        if (flat == IntPtr.Zero)
        {
            DeleteObject(full);
            return IntPtr.Zero;
        }

        return CombineRegions(full, flat);
    }

    private static IntPtr BuildRoundedRegion(RectInt32 rect, int radius)
    {
        var r = Math.Clamp(radius, 0, Math.Min(rect.Width, rect.Height) / 2);
        var rgn = CreateRoundRectRgn(rect.X, rect.Y, rect.X + rect.Width + 1, rect.Y + rect.Height + 1, r * 2, r * 2);
        return rgn;
    }

    /// <summary>展开 / 收起中间帧：圆角矩形向贴边一侧补方，从气泡 D 形过渡到整张卡片。</summary>
    private static IntPtr BuildMorphRegion(RectInt32 rect, string edge, int radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return IntPtr.Zero;

        var full = BuildRoundedRegion(rect, radius);
        if (full == IntPtr.Zero) return IntPtr.Zero;

        var l = rect.X;
        var t = rect.Y;
        var w = rect.Width;
        var h = rect.Height;
        var flat = edge switch
        {
            "left" => CreateRectRgn(l, t, l + w / 2 + 1, t + h + 1),
            "top" => CreateRectRgn(l, t, l + w + 1, t + h / 2 + 1),
            "bottom" => CreateRectRgn(l, t + h / 2, l + w + 1, t + h + 1),
            _ => CreateRectRgn(l + w / 2, t, l + w + 1, t + h + 1),
        };
        if (flat == IntPtr.Zero)
        {
            DeleteObject(full);
            return IntPtr.Zero;
        }

        return CombineRegions(full, flat);
    }

    private static IntPtr CombineRegions(IntPtr a, IntPtr b)
    {
        var dest = CreateRectRgn(0, 0, 0, 0);
        if (dest == IntPtr.Zero)
        {
            DeleteObject(a);
            DeleteObject(b);
            return IntPtr.Zero;
        }

        var ok = CombineRgn(dest, a, b, RgnOr);
        DeleteObject(a);
        DeleteObject(b);
        if (ok == 0)
        {
            DeleteObject(dest);
            return IntPtr.Zero;
        }
        return dest;
    }
}
