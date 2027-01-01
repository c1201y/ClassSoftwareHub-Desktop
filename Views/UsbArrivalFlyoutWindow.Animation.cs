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
    // ── 动画 ──────────────────────────────────────────────────────────────

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

    private static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    private static RectInt32 LerpRect(RectInt32 a, RectInt32 b, double t) => new(
        (int)Math.Round(a.X + (b.X - a.X) * t),
        (int)Math.Round(a.Y + (b.Y - a.Y) * t),
        (int)Math.Round(a.Width + (b.Width - a.Width) * t),
        (int)Math.Round(a.Height + (b.Height - a.Height) * t));

    private static Point LerpPoint(Point a, Point b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private void SetFlyingIcon(Point centerDip, double fontSize)
    {
        Canvas.SetLeft(FlyingIcon, centerDip.X - FlyingIcon.Width / 2.0);
        Canvas.SetTop(FlyingIcon, centerDip.Y - FlyingIcon.Height / 2.0);
        FlyingGlyph.FontSize = fontSize;
    }

    /// <summary>逐帧回调（合成器帧时钟驱动，不激活窗口；带看门狗兜住掉帧）。</summary>
    private void Tween(double ms, Func<double, double> ease, Action<double> step, Action? done = null)
    {
        StopSlide();

        var epoch = _slideEpoch;
        var sw = Stopwatch.StartNew();
        _animating = true;

        void Finish()
        {
            if (epoch != _slideEpoch) return;
            StopSlide();
            _animating = false;
            done?.Invoke();
        }

        EventHandler<object> onFrame = (_, _) =>
        {
            if (epoch != _slideEpoch) return;

            var t = Math.Clamp(sw.Elapsed.TotalMilliseconds / ms, 0, 1);
            step(ease(t));

            if (t < 1) return;
            Finish();
        };

        _slideFrame = onFrame;
        CompositionTarget.Rendering += onFrame;

        var watchdog = DispatcherQueue.CreateTimer();
        watchdog.Interval = TimeSpan.FromMilliseconds(ms + 400);
        watchdog.IsRepeating = false;
        watchdog.Tick += (_, _) =>
        {
            if (epoch != _slideEpoch) return;
            step(ease(1));
            Finish();
        };
        _slideWatchdog = watchdog;
        watchdog.Start();
    }

    private void StopSlide()
    {
        _slideEpoch++;

        if (_slideFrame is not null)
        {
            try { CompositionTarget.Rendering -= _slideFrame; }
            catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:StopSlide", ex); }
            _slideFrame = null;
        }

        try
        {
            _slideWatchdog?.Stop();
        }
        catch (Exception ex) { AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:StopSlide", ex); }
        _slideWatchdog = null;
    }
}
