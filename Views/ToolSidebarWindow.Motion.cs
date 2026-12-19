using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;
























public sealed partial class ToolSidebarWindow
{

    private EventHandler<object>? _slideFrame;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _slideWatchdog;

    private Windows.Graphics.RectInt32? _restRect;

    private int _slideEpoch;

    private void SlideInFromEdge()
    {
        if (_appWindow is null) return;
        StopSlide();                                     

        var size = PlannedSize();                        
        var finalPos = EdgePosition(size.Width, size.Height);
        _restRect = new Windows.Graphics.RectInt32(finalPos.X, finalPos.Y, size.Width, size.Height);   

        
        
        var start = OutwardOffset(finalPos, (int)((IsFlat ? size.Height : size.Width) / 2.0));

        
        
        try { _appWindow.MoveAndResize(new RectInt32(start.X, start.Y, size.Width, size.Height)); }
        catch (Exception ex) { Log("滑入落位失败: " + ex.Message); }
        ApplyRoundRegion(size);                           

        TweenWindow(start, finalPos, Services.Overlay.OverlayMotion.ExpandSlideMs);
    }

    private void TweenWindow(PointInt32 from, PointInt32 to, double ms, Action? done = null)
    {
        if (_appWindow is null) return;
        StopSlide();

        var epoch = ++_slideEpoch;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var hwnd = WindowNative.GetWindowHandle(this);

        EventHandler<object> onFrame = (_, _) =>
        {
            if (epoch != _slideEpoch) return;                

            var t = Math.Clamp(sw.Elapsed.TotalMilliseconds / ms, 0, 1);
            var e = 1 - Math.Pow(1 - t, 3);              
            var x = (int)Math.Round(from.X + (to.X - from.X) * e);
            var y = (int)Math.Round(from.Y + (to.Y - from.Y) * e);
            _ = SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSizeFlag | SwpNoZOrderFlag | SwpNoActivateFlag);

            if (t < 1) return;
            StopSlide();
            _ = SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, 0, 0, SwpNoSizeFlag | SwpNoZOrderFlag | SwpNoActivateFlag);
            try { _restRect = new Windows.Graphics.RectInt32(to.X, to.Y, _appWindow.Size.Width, _appWindow.Size.Height); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Motion.cs:104", __ex); }
            done?.Invoke();                                  
        };
        _slideFrame = onFrame;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onFrame;

        
        var watchdog = DispatcherQueue.CreateTimer();
        watchdog.Interval = TimeSpan.FromMilliseconds(ms + Services.Overlay.OverlayMotion.SlideWatchdogGraceMs);
        watchdog.IsRepeating = false;
        watchdog.Tick += (_, _) =>
        {
            if (epoch != _slideEpoch) return;
            StopSlide();
            _ = SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, 0, 0, SwpNoSizeFlag | SwpNoZOrderFlag | SwpNoActivateFlag);
            try { _restRect = new Windows.Graphics.RectInt32(to.X, to.Y, _appWindow.Size.Width, _appWindow.Size.Height); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Motion.cs:119", __ex); }
            done?.Invoke();
        };
        _slideWatchdog = watchdog;
        watchdog.Start();
    }

    private bool SlideOutToEdge(Action done)
    {
        if (_appWindow is null) return false;
        StopSlide();

        var from = _appWindow.Position;
        var size = _appWindow.Size;

        
        
        
        
        
        var thickness = IsFlat ? size.Height : size.Width;
        var to = OutwardOffset(from, thickness + 2);
        TweenWindow(from, to, Services.Overlay.OverlayMotion.CollapseSlideMs, done);
        return true;
    }

    private void StopSlide()
    {
        _slideEpoch++;                                    
        if (_slideFrame is not null)
        {
            try { Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _slideFrame; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Motion.cs:150", __ex); }
            _slideFrame = null;
        }
        _slideWatchdog?.Stop();
        _slideWatchdog = null;
    }

    private void PlaySlideIn()
    {
        try
        {
            var v = ElementCompositionPreview.GetElementVisual(Panel);
            var compositor = v.Compositor;

            var from = IsFlat
                ? new Vector3(0, Edge == "top" ? -56f : 56f, 0)
                : new Vector3(Edge == "left" ? -56f : 56f, 0, 0);

            v.Offset = from;
            v.Opacity = 0.4f;

            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(1f, Vector3.Zero,
                compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
            slide.Duration = TimeSpan.FromMilliseconds(Services.Overlay.OverlayMotion.ContentSlideInMs);
            v.StartAnimation("Offset", slide);

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f);
            fade.Duration = TimeSpan.FromMilliseconds(Services.Overlay.OverlayMotion.ContentSlideInMs);
            v.StartAnimation("Opacity", fade);
        }
        catch (Exception ex)
        {
            Log("滑入动画失败: " + ex.Message);
        }
    }
}
