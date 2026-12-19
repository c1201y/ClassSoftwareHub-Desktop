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

    private bool _pressed;

    private bool _dragging;

    private POINT _dragStart;

    private PointInt32 _dragOrigin;

    private double _pressInWindowDipX;        

    private double _pressInWindowDipY;

    private bool _useSnapToFinger;            

    private int _pressOffsetPx;               

    private int _pressOffsetPy;

    private bool _loggedSource;               

    private int _lastTargetX;                 

    private int _lastTargetY;

    private int _dragSamples;                 

    private void Strip_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_appWindow is null) return;
        StopSlide();                                     
        _dragOrigin = _appWindow.Position;
        _dragging = false;

        
        
        
        
        
        _useSnapToFinger = !IsMousePointer(e);
        if (_useSnapToFinger)
        {
            var press = e.GetCurrentPoint(Root).Position;
            _pressInWindowDipX = press.X;
            _pressInWindowDipY = press.Y;

            
            var pressScale = DpiScaleOf();
            _pressOffsetPx = (int)Math.Round(press.X * pressScale);
            _pressOffsetPy = (int)Math.Round(press.Y * pressScale);
        }
        else
        {
            PointerScreenPoint(e, out _dragStart);       
        }

        _pressed = true;
        _loggedSource = false;
        _lastTargetX = _dragOrigin.X;
        _lastTargetY = _dragOrigin.Y;
        _dragSamples = 0;
        _idle.Stop();
        Log($"按下: device={e.Pointer.PointerDeviceType} pointerId={e.Pointer.PointerId} 算法={(_useSnapToFinger ? "跟随手指" : "绝对位移")} 屏幕点=({_dragStart.X},{_dragStart.Y}) 窗口=({_dragOrigin.X},{_dragOrigin.Y})");
        if (sender is UIElement u) u.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Strip_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed || _appWindow is null) return;

        int targetX;
        int targetY;

        if (_useSnapToFinger)
        {
            
            
            if (TryGetPointerScreenPoint(e, out var abs))
            {
                LogSource("系统指针坐标(绝对)");
                targetX = abs.X - _pressOffsetPx;
                targetY = abs.Y - _pressOffsetPy;
            }
            else
            {
                
                
                
                
                
                
                
                
                LogSource("窗口相对·绝对推算");
                var scale = DpiScaleOf();
                var cur = e.GetCurrentPoint(Root).Position;
                var real = WindowRectNow();

                targetX = real.X + (int)Math.Round(cur.X * scale) - _pressOffsetPx;
                targetY = real.Y + (int)Math.Round(cur.Y * scale) - _pressOffsetPy;
                LogDrag(cur.X, cur.Y, targetX - real.X, targetY - real.Y, targetX, targetY);
            }
        }
        else
        {
            if (!PointerScreenPoint(e, out var pt)) return;
            targetX = _dragOrigin.X + (pt.X - _dragStart.X);
            targetY = _dragOrigin.Y + (pt.Y - _dragStart.Y);
        }

        if (!_dragging && Math.Abs(targetX - _dragOrigin.X) + Math.Abs(targetY - _dragOrigin.Y) < 8)
        {
            return;                                      
        }

        _dragging = true;

        
        
        if (IsDual) targetX = _dragOrigin.X;

        if (targetX == _lastTargetX && targetY == _lastTargetY) { e.Handled = true; return; }
        _lastTargetX = targetX;
        _lastTargetY = targetY;

        _appWindow.Move(new PointInt32(targetX, targetY));

        
        
        
        
        
        {
            var wa = WorkArea();
            var flatEdge = _edge is "top" or "bottom";
            var along = flatEdge ? wa.Width : wa.Height;
            var mine = flatEdge ? _appWindow.Size.Width : _appWindow.Size.Height;
            var span = Math.Max(0, along - mine);
            var alongPos = flatEdge ? targetX - wa.X : targetY - wa.Y;

            _liveRatio = span <= 0 ? 0.5 : Math.Clamp(alongPos / (double)span, 0, 1);

            
            
            Core.AppLog.Info("sidebar",
                $"拖动 edge={_edge} flat={flatEdge} along={alongPos} span={span} ratio={_liveRatio:F3} " +
                $"target=({targetX},{targetY})");
        }

        
        if (IsDual) FollowPartner(targetY, _appWindow.Size.Height);

        e.Handled = true;
    }

    private static bool PointerScreenPoint(PointerRoutedEventArgs e, out POINT pt)
    {
        pt = default;
        try
        {
            if (GetCursorPos(out var cursor))
            {
                pt = cursor;
                return true;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Drag.cs:218", __ex); }

        return false;
    }

    private static bool TryGetPointerScreenPoint(PointerRoutedEventArgs e, out POINT pt)
    {
        pt = default;
        try
        {
            var id = e.Pointer.PointerId;
            if (id == 0) return false;
            if (!GetPointerInfo(id, out var info)) return false;
            if (info.pointerId != id) return false;                     
            if (info.pointerType != 2 && info.pointerType != 3) return false;   
            if (info.ptPixelLocation.X == 0 && info.ptPixelLocation.Y == 0) return false;

            pt = new POINT(info.ptPixelLocation.X, info.ptPixelLocation.Y);
            return true;
        }
        catch { return false; }
    }

    private void LogSource(string src)
    {
        if (_loggedSource) return;
        _loggedSource = true;
        Log($"拖动坐标源: {src}");
    }

    private void LogDrag(double curDipX, double curDipY, double dxF, double dyF, int tx, int ty)
    {
        if (++_dragSamples > 40) return;
        try
        {
            var real = WindowRectNow();
            var said = _appWindow?.Position ?? new PointInt32(-1, -1);
            Log($"样本{_dragSamples}: 读数=({curDipX:0.0},{curDipY:0.0}) 手偏=({dxF:0.0},{dyF:0.0}) 目标=({tx},{ty}) 实读=({real.X},{real.Y}) 自称=({said.X},{said.Y})");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Drag.cs:257", __ex); }
    }

    private PointInt32 WindowRectNow()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var r))
                return new PointInt32(r.Left, r.Top);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Drag.cs:268", __ex); }

        return _appWindow?.Position ?? new PointInt32(0, 0);
    }

    private double DpiScaleOf()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero)
            {
                var dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) return dpi / 96.0;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Drag.cs:284", __ex); }

        return 1.0;
    }

    private static bool IsMousePointer(PointerRoutedEventArgs e)
    {
        try
        {
            return string.Equals(e.Pointer.PointerDeviceType.ToString(), "Mouse", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private void Strip_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        if (sender is UIElement u) u.ReleasePointerCapture(e.Pointer);

        if (_dragging)
        {
            _dragging = false;
            DockToNearestEdge();
        }
        else
        {
            Expand();                                      
        }

        e.Handled = true;
    }

    private void DockToNearestEdge()
    {
        if (_appWindow is null) return;
        try
        {
            var work = WorkArea();
            var size = _appWindow.Size;
            var pos = _appWindow.Position;

            double cx = pos.X + size.Width / 2.0;
            double cy = pos.Y + size.Height / 2.0;

            var dl = Math.Abs(cx - work.X);
            var dr = Math.Abs(work.X + work.Width - cx);

            string edge;
            if (IsDual)
            {
                edge = _edge;                            
            }
            else
            {
                var dt = Math.Abs(cy - work.Y);
                var db = Math.Abs(work.Y + work.Height - cy);
                var min = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
                edge = min == dl ? "left" : min == dr ? "right" : min == dt ? "top" : "bottom";

                if (IsFreeMode)
                {
                    App.Settings.Current.SidebarFreeEdge = edge;    
                }
                else
                {
                    
                    if (edge is "top" or "bottom") edge = dl <= dr ? "left" : "right";
                    App.Settings.Current.SidebarEdge = edge;
                }
            }

            
            
            
            
            App.Settings.Current.SidebarPosRatio = _liveRatio;
            App.Settings.Save();

            
            
            
            
            if (edge != _edge)
            {
                Log("换边: " + _edge + " → " + edge);

                
                
                
                
                
                var flatNew = edge is "top" or "bottom";
                var alongNow = flatNew ? cx - work.X : cy - work.Y;
                var mineNow = flatNew ? Math.Max(1, _appWindow?.Size.Width ?? 1) : Math.Max(1, _appWindow?.Size.Height ?? 1);
                var spanNow = Math.Max(0, (flatNew ? work.Width : work.Height) - mineNow);
                var newRatio = spanNow <= 0 ? 0.5 : Math.Clamp(alongNow / (double)spanNow, 0, 1);

                
                
                ApplySetting(edge, newRatio);
                return;
            }

            SnapToSetting();

            
            Partner()?.SnapToSetting();
        }
        catch (Exception ex)
        {
            Log("换边失败: " + ex.Message);
        }
    }

    private void FollowPartner(int myY, int myHeight)
    {
        var other = Partner();
        if (other is null) return;
        try
        {
            var work = WorkArea();
            var free = Math.Max(0, work.Height - myHeight);
            _liveRatio = free <= 0 ? 0.5 : Math.Clamp((myY - work.Y) / (double)free, 0, 1);

            
            
            
            
            other._liveRatio = _liveRatio;
            other.MoveToEdge(verify: false);
        }
        catch (Exception ex)
        {
            Log("联动对面失败: " + ex.Message);
        }
    }
}
