using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Usb;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// U 盘防撞提醒卡片（2026-12-26 加）：教学提示风格，插图在上、提示文字与关闭按钮在下。
/// 从设置里选定的 USB 接口位置附近弹出（贴停靠边内侧），不抢前台、约 8 秒自动收起。
/// </summary>
public sealed partial class UsbPortWarningWindow : Window
{
    private const double WidthDip = 348;
    private const double FallbackHeightDip = 210;
    private const int AutoHideMs = 8000;
    private const double SlideDip = 14;

    private readonly FlyoutChrome _chrome;
    private readonly DispatcherQueueTimer _autoTimer;

    /// <summary>窗口句柄（U 盘浮窗判焦点时把提醒窗也算作本应用的窗，避免一点它浮窗就收）。</summary>
    public IntPtr Hwnd => _chrome.Hwnd;
    private readonly double _heightDip;
    private bool _visible;
    private Storyboard? _story;

    public UsbPortWarningWindow()
    {
        InitializeComponent();
        ThemeHost.Apply(Root);

        _chrome = new FlyoutChrome(this, Root, Panel, "U 盘提醒", alwaysOnTop: true);

        double measured = 0;
        try
        {
            Root.Measure(new Size(WidthDip, double.PositiveInfinity));
            measured = Root.DesiredSize.Height;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbPortWarningWindow", "Views/UsbPortWarningWindow.xaml.cs:Measure", ex);
        }
        _heightDip = measured > 140 ? Math.Ceiling(measured) : FallbackHeightDip;

        _autoTimer = DispatcherQueue.CreateTimer();
        _autoTimer.IsRepeating = false;
        _autoTimer.Interval = TimeSpan.FromMilliseconds(AutoHideMs);
        _autoTimer.Tick += (_, _) =>
        {
            _autoTimer.Stop();
            UsbPortReminder.Dismiss();
        };

        Closed += (_, _) =>
        {
            try { _autoTimer.Stop(); } catch { }
            _visible = false;
        };
    }

    /// <summary>按设置的接口位置重新定位并弹出（重复插入时重置自动收起计时）。</summary>
    public void ShowAt(string edge, double ratio)
    {
        _autoTimer.Stop();

        var bounds = DisplayArea.Primary.OuterBounds;
        var work = DisplayArea.Primary.WorkArea;
        var scale = Math.Clamp(_chrome.Scale, 0.75, 4.0);
        var w = Math.Max(200, (int)Math.Round(WidthDip * scale));
        var h = Math.Max(120, (int)Math.Round(_heightDip * scale));
        var loc = new UsbPortLocation(edge, ratio);
        var (portX, portY) = UsbPortPositions.ToScreenPixel(loc, bounds);

        var margin = (int)Math.Round(12 * scale);
        var gap = (int)Math.Round(12 * scale);
        int baseX, baseY;
        switch (edge)
        {
            case "top":
                baseX = portX - w / 2;
                baseY = work.Y + margin;
                break;
            case "left":
                baseX = work.X + margin;
                baseY = portY - h / 2;
                break;
            case "right":
                baseX = work.X + work.Width - margin - w;
                baseY = portY - h / 2;
                break;
            default:
                baseX = portX - w / 2;
                baseY = work.Y + work.Height - margin - h;
                break;
        }

        var (x, y) = PlaceTip(edge, baseX, baseY, w, h, margin, gap, work);

        if (!_visible)
        {
            _chrome.Present(new PointInt32(x, y), w, h, activate: false);
            _visible = true;
            _chrome.Finish(Root.ActualTheme == ElementTheme.Dark);   // 显示之后再调
        }
        else
        {
            _chrome.AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        }

        // 流光层也是置顶的分层窗口：每次弹出后把提醒抬到流光上面，别让光盖住文字
        try
        {
            _ = SetWindowPos(_chrome.Hwnd, new IntPtr(-1), 0, 0, 0, 0,
                0x0001 | 0x0002 | 0x0010);
        }
        catch { }

        PlayIn(edge);

        _autoTimer.Interval = TimeSpan.FromMilliseconds(AutoHideMs);
        _autoTimer.Start();
    }

    /// <summary>淡出并隐藏（供关闭按钮 / 自动收起调用）。</summary>
    public void Dismiss()
    {
        try { _autoTimer.Stop(); } catch { }
        if (!_visible) return;

        StopStory();
        var sb = new Storyboard();
        var op = new DoubleAnimation
        {
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(150)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        Storyboard.SetTarget(op, Root);
        Storyboard.SetTargetProperty(op, "Opacity");
        sb.Children.Add(op);
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_story, sb)) return;
            _story = null;
            if (!_visible) return;
            _visible = false;
            try { _chrome.HideDirect(); } catch { }
        };
        _story = sb;
        sb.Begin();
    }

    public void CloseForExit()
    {
        StopStory();
        try { _autoTimer.Stop(); } catch { }
        try { _chrome.HideDirect(); } catch { }
        _visible = false;
        try { Close(); } catch { }
    }

    /// <summary>
    /// 提醒卡片默认贴着停靠边内侧；如果和已经展开的 U 盘卡片撞上，就先往同边的上下（左右）让，
    /// 再往另一侧错开，保证两张卡片不叠在一起。
    /// </summary>
    private static (int X, int Y) PlaceTip(string edge, int baseX, int baseY, int w, int h, int margin, int gap, RectInt32 work)
    {
        var preferred = ClampTip(baseX, baseY, w, h, margin, work);
        var occupied = UsbArrivalFlyoutWindow.GetExpandedScreenRects();
        if (occupied.Count == 0) return (preferred.X, preferred.Y);

        bool Hits(RectInt32 r)
        {
            foreach (var o in occupied)
            {
                if (r.X < o.X + o.Width && o.X < r.X + r.Width &&
                    r.Y < o.Y + o.Height && o.Y < r.Y + r.Height)
                    return true;
            }
            return false;
        }

        var preferredRect = new RectInt32(preferred.X, preferred.Y, w, h);
        if (!Hits(preferredRect)) return (preferred.X, preferred.Y);

        var minX = work.X + margin;
        var maxX = Math.Max(minX, work.X + work.Width - margin - w);
        var minY = work.Y + margin;
        var maxY = Math.Max(minY, work.Y + work.Height - margin - h);

        // 与停靠边垂直方向先试（保持提醒正对接口点），再试沿边方向
        var verticalEdge = edge is "top" or "bottom";

        for (var pass = 0; pass < 2; pass++)
        {
            var tryVertical = (pass == 0) == verticalEdge;
            foreach (var o in occupied)
            {
                int cx, cy;
                if (tryVertical)
                {
                    cx = preferred.X;

                    cy = o.Y - gap - h;
                    if (cy >= minY)
                    {
                        var r = new RectInt32(cx, cy, w, h);
                        if (!Hits(r) && cy <= maxY) return (cx, cy);
                    }

                    cy = o.Y + o.Height + gap;
                    if (cy <= maxY)
                    {
                        var r = new RectInt32(cx, cy, w, h);
                        if (!Hits(r) && cy >= minY) return (cx, cy);
                    }
                }
                else
                {
                    cy = preferred.Y;

                    cx = o.X - gap - w;
                    if (cx >= minX)
                    {
                        var r = new RectInt32(cx, cy, w, h);
                        if (!Hits(r) && cx <= maxX) return (cx, cy);
                    }

                    cx = o.X + o.Width + gap;
                    if (cx <= maxX)
                    {
                        var r = new RectInt32(cx, cy, w, h);
                        if (!Hits(r) && cx >= minX) return (cx, cy);
                    }
                }
            }
        }

        return (preferred.X, preferred.Y);
    }

    private static (int X, int Y) ClampTip(int x, int y, int w, int h, int margin, RectInt32 work)
    {
        var minX = work.X + margin;
        var maxX = Math.Max(minX, work.X + work.Width - margin - w);
        var minY = work.Y + margin;
        var maxY = Math.Max(minY, work.Y + work.Height - margin - h);
        return (Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
    }

    private void PlayIn(string edge)
    {
        StopStory();
        Root.Opacity = 0;
        RootTranslate.X = edge == "left" ? -SlideDip : edge == "right" ? SlideDip : 0;
        RootTranslate.Y = edge == "top" ? -SlideDip : edge == "bottom" ? SlideDip : 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard();

        var op = new DoubleAnimation
        {
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = ease,
        };
        Storyboard.SetTarget(op, Root);
        Storyboard.SetTargetProperty(op, "Opacity");
        sb.Children.Add(op);

        if (RootTranslate.X != 0)
        {
            var tx = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(250)),
                EasingFunction = ease,
            };
            Storyboard.SetTarget(tx, RootTranslate);
            Storyboard.SetTargetProperty(tx, "X");
            sb.Children.Add(tx);
        }
        else
        {
            var ty = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(250)),
                EasingFunction = ease,
            };
            Storyboard.SetTarget(ty, RootTranslate);
            Storyboard.SetTargetProperty(ty, "Y");
            sb.Children.Add(ty);
        }

        _story = sb;
        sb.Begin();
    }

    private void StopStory()
    {
        try { _story?.Stop(); } catch { }
        _story = null;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        UsbPortReminder.Dismiss();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
