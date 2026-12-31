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
    // ── 气泡 / 卡片几何 ───────────────────────────────────────────────────

    private void LoadBubbleDock()
    {
        try
        {
            var raw = App.Settings.Current.UsbBubbleDock;
            if (string.IsNullOrWhiteSpace(raw)) return;

            var parts = raw.Split(':');
            if (parts.Length != 2) return;

            var edge = parts[0].Trim().ToLowerInvariant();
            if (edge is not ("left" or "right" or "top" or "bottom")) return;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio)) return;

            _bubbleEdge = edge;
            _bubbleRatio = Math.Clamp(ratio, 0.0, 1.0);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:LoadBubbleDock", ex);
        }
    }

    private void SaveBubbleDock()
    {
        try
        {
            if (double.IsNaN(_bubbleRatio)) return;
            App.Settings.Current.UsbBubbleDock =
                $"{_bubbleEdge}:{_bubbleRatio.ToString("0.###", CultureInfo.InvariantCulture)}";
            App.Settings.Save();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SaveBubbleDock", ex);
        }
    }

    private int BubbleSizePx() => (int)Math.Round(CurrentBubbleSizeDip() * _chrome.Scale);

    private int CardWidthPx() => (int)Math.Round(PanelWidthDip * _chrome.Scale);

    private double MeasureCardHeightDip()
    {
        try
        {
            ContentHost.Measure(new Size(PanelWidthDip - 2, double.PositiveInfinity));
            var desired = ContentHost.DesiredSize.Height;
            if (desired > 0) return Math.Max(desired + 2, MinHeightDip);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:MeasureCardHeightDip", ex);
        }
        return MinHeightDip;
    }

    /// <summary>按停靠边与比例求气泡的屏幕矩形（NaN = 默认贴右下、距底 20dip）。</summary>
    private RectInt32 DockBubbleRect(string edge, double ratio, int size)
    {
        var work = DisplayArea.Primary.WorkArea;
        var margin = (int)Math.Round(MarginDip * _chrome.Scale);

        if (edge is "left" or "right")
        {
            var travel = Math.Max(0, work.Height - size);
            var y = double.IsNaN(ratio)
                ? work.Y + work.Height - margin - size
                : work.Y + (int)Math.Round(ratio * travel);
            y = Math.Clamp(y, work.Y, work.Y + travel);
            var x = edge == "left" ? work.X : work.X + work.Width - size;
            return new RectInt32(x, y, size, size);
        }

        var wTravel = Math.Max(0, work.Width - size);
        var bx = double.IsNaN(ratio)
            ? work.X + work.Width - margin - size
            : work.X + (int)Math.Round(ratio * wTravel);
        bx = Math.Clamp(bx, work.X, work.X + wTravel);
        var by = edge == "top" ? work.Y : work.Y + work.Height - size;
        return new RectInt32(bx, by, size, size);
    }

    /// <summary>
    /// 气泡对应的卡片窗口矩形：卡片贴着停靠边那一侧（无缝隙），气泡落在卡片四个角之一，
    /// 这样窗口区域能从气泡形状平滑长成整张卡片。
    /// </summary>
    private RectInt32 CardRectForBubble(string edge, RectInt32 bubble, int w, int h)
    {
        var work = DisplayArea.Primary.WorkArea;
        int x, y;

        if (edge is "left" or "right")
        {
            x = edge == "left" ? work.X : work.X + work.Width - w;
            y = bubble.Y + bubble.Height - h;                 // 默认向上展开（气泡在卡片底角）
            if (y < work.Y) y = bubble.Y;                      // 上方放不下就向下展开（气泡在卡片顶角）
            y = Math.Clamp(y, work.Y, Math.Max(work.Y, work.Y + work.Height - h));
        }
        else
        {
            y = edge == "top" ? work.Y : work.Y + work.Height - h;
            x = bubble.X + bubble.Width - w;                   // 默认向左展开（气泡在卡片右角）
            if (x < work.X) x = bubble.X;
            x = Math.Clamp(x, work.X, Math.Max(work.X, work.X + work.Width - w));
        }

        return new RectInt32(x, y, w, h);
    }

    private RectInt32 LocalBubbleRect()
    {
        var local = new RectInt32(
            _bubbleRect.X - _currentRect.X,
            _bubbleRect.Y - _currentRect.Y,
            _bubbleRect.Width,
            _bubbleRect.Height);
        return local;
    }

    private Point BubbleIconCenterDip()
    {
        var scale = _chrome.Scale;
        var local = LocalBubbleRect();
        return new Point((local.X + local.Width / 2.0) / scale, (local.Y + local.Height / 2.0) / scale);
    }

    private Point CardIconCenterDip()
    {
        try
        {
            var p = CardIcon.TransformToVisual(Root).TransformPoint(
                new Point(CardIcon.ActualWidth / 2.0, CardIcon.ActualHeight / 2.0));
            if (p.X > 0 && p.Y > 0) return p;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:CardIconCenterDip", ex);
        }
        return new Point(27, 27);
    }

    private RectInt32 BubbleRectOrDock()
    {
        if (_bubbleRect.Width > 0) return _bubbleRect;
        return DockBubbleRect(_bubbleEdge, _bubbleRatio, BubbleSizePx());
    }

    /// <summary>多台 U 盘时让新气泡沿同一条边错开，别叠在一起。</summary>
    private void AvoidOverlapWithSiblings()
    {
        if (_windows.Count <= 1) return;

        try
        {
            var scale = _chrome.Scale;
            var size = BubbleSizePx();
            var work = DisplayArea.Primary.WorkArea;
            var gap = (int)Math.Round(10 * scale);
            var step = size + gap;
            var vertical = _bubbleEdge is "left" or "right";
            var travel = vertical ? Math.Max(0, work.Height - size) : Math.Max(0, work.Width - size);
            if (travel <= 0) return;

            var baseRect = DockBubbleRect(_bubbleEdge, _bubbleRatio, size);
            var basePos = vertical ? baseRect.Y - work.Y : baseRect.X - work.X;

            bool Overlaps(RectInt32 r)
            {
                foreach (var w in _windows)
                {
                    if (ReferenceEquals(w, this)) continue;
                    var o = w.BubbleRectOrDock();
                    if (o.Width <= 0) continue;
                    if (r.X < o.X + o.Width && o.X < r.X + r.Width &&
                        r.Y < o.Y + o.Height && o.Y < r.Y + r.Height)
                        return true;
                }
                return false;
            }

            for (var i = 1; i <= 40; i++)
            {
                for (var dir = -1; dir <= 1; dir += 2)
                {
                    var pos = basePos + dir * i * step;
                    if (pos < 0 || pos > travel) continue;

                    var rect = vertical
                        ? new RectInt32(baseRect.X, work.Y + pos, size, size)
                        : new RectInt32(work.X + pos, baseRect.Y, size, size);
                    if (Overlaps(rect)) continue;

                    _bubbleRatio = Math.Clamp(pos / (double)travel, 0.0, 1.0);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:AvoidOverlapWithSiblings", ex);
        }
    }
}
