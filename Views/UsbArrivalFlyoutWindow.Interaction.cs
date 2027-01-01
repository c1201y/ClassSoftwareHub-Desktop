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
    // ── 气泡交互（照 ToolSidebarWindow.Drag.cs 的折叠条：普通 Grid 接 XAML 指针事件） ──
    // ⚠️ 别用 Button：Button 自带的 Click 会在松手时抢先触发，把拖动误判成单击；
    //    也别用窗口 WM_LBUTTONDOWN：WinUI 3 的鼠标输入走 WM_POINTER，收不到这些消息。

    private void Bubble_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_visible || !_collapsed || _pressingBubble) return;
        try
        {
            if (!GetCursorPos(out var p)) return;
            _pressingBubble = true;
            _draggingBubble = false;
            _pressCursor = new PointInt32(p.X, p.Y);
            _pressBubbleRect = _bubbleRect;
            _localOffsetAtPress = new PointInt32(
                _bubbleRect.X - _currentRect.X,
                _bubbleRect.Y - _currentRect.Y);
            if (sender is UIElement u) u.CapturePointer(e.Pointer);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerPressed", ex);
        }
    }

    private void Bubble_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble || !_visible || !_collapsed) return;
        try
        {
            if (!GetCursorPos(out var p)) return;

            var dx = p.X - _pressCursor.X;
            var dy = p.Y - _pressCursor.Y;
            // 与侧边栏折叠条一致：鼠标累计位移到 8px 才算拖动，否则仍算单击
            if (!_draggingBubble)
            {
                if (Math.Abs(dx) + Math.Abs(dy) < 8) return;
                _draggingBubble = true;
            }

            var work = DisplayArea.Primary.WorkArea;
            var w = _pressBubbleRect.Width;
            var h = _pressBubbleRect.Height;
            var x = Math.Clamp(_pressBubbleRect.X + dx, work.X, Math.Max(work.X, work.X + work.Width - w));
            var y = Math.Clamp(_pressBubbleRect.Y + dy, work.Y, Math.Max(work.Y, work.Y + work.Height - h));

            _bubbleRect = new RectInt32(x, y, w, h);
            var win = new RectInt32(
                x - _localOffsetAtPress.X,
                y - _localOffsetAtPress.Y,
                _currentRect.Width,
                _currentRect.Height);
            ApplyRect(win);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerMoved", ex);
        }
    }

    private void Bubble_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble) return;
        var wasDragging = _draggingBubble;
        _pressingBubble = false;
        _draggingBubble = false;
        try
        {
            try { if (sender is UIElement u) u.ReleasePointerCapture(e.Pointer); } catch { }
            e.Handled = true;
            if (!_visible || !_collapsed) return;

            if (wasDragging) SnapBubbleToNearestEdge();
            else ExpandNow();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerReleased", ex);
        }
    }

    private void Bubble_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressingBubble) return;
        var wasDragging = _draggingBubble;
        _pressingBubble = false;
        _draggingBubble = false;
        try
        {
            if (wasDragging && _visible && _collapsed) SnapBubbleToNearestEdge();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:Bubble_PointerCaptureLost", ex);
        }
    }

    private void SnapBubbleToNearestEdge()
    {
        if (!_visible || !_collapsed) return;

        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var fromBubble = _bubbleRect;
            var w = fromBubble.Width;
            var h = fromBubble.Height;

            var dl = fromBubble.X - work.X;
            var dr = work.X + work.Width - (fromBubble.X + w);
            var dt = fromBubble.Y - work.Y;
            var db = work.Y + work.Height - (fromBubble.Y + h);

            string edge;
            if (dl <= dr && dl <= dt && dl <= db) edge = "left";
            else if (dr <= dt && dr <= db) edge = "right";
            else if (dt <= db) edge = "top";
            else edge = "bottom";

            RectInt32 targetBubble;
            double ratio;
            if (edge is "left" or "right")
            {
                var travel = Math.Max(1, work.Height - h);
                var y = Math.Clamp(fromBubble.Y, work.Y, work.Y + travel);
                targetBubble = new RectInt32(edge == "left" ? work.X : work.X + work.Width - w, y, w, h);
                ratio = (double)(y - work.Y) / travel;
            }
            else
            {
                var travel = Math.Max(1, work.Width - w);
                var x = Math.Clamp(fromBubble.X, work.X, work.X + travel);
                targetBubble = new RectInt32(x, edge == "top" ? work.Y : work.Y + work.Height - h, w, h);
                ratio = (double)(x - work.X) / travel;
            }

            var scale = _chrome.Scale;
            var cardW = CardWidthPx();
            var cardH = (int)Math.Round(MeasureCardHeightDip() * scale);
            var targetCard = CardRectForBubble(edge, targetBubble, cardW, cardH);
            var localBubble = new RectInt32(
                targetBubble.X - targetCard.X,
                targetBubble.Y - targetCard.Y,
                w, h);

            _bubbleEdge = edge;
            _bubbleRatio = Math.Clamp(ratio, 0.0, 1.0);

            // 气泡局部位置固定为目标停靠形状，窗口位置每帧倒推，让气泡从松手处滑到吸附点
            var setLeft = localBubble.X / scale;
            var setTop = localBubble.Y / scale;
            Canvas.SetLeft(ExpandButton, setLeft);
            Canvas.SetTop(ExpandButton, setTop);

            var fromX = fromBubble.X;
            var fromY = fromBubble.Y;
            var toX = targetBubble.X;
            var toY = targetBubble.Y;

            Tween(SnapMs, EaseOutCubic, t =>
            {
                var bx = (int)Math.Round(fromX + (toX - fromX) * t);
                var by = (int)Math.Round(fromY + (toY - fromY) * t);
                _bubbleRect = new RectInt32(bx, by, w, h);
                ApplyRect(new RectInt32(bx - localBubble.X, by - localBubble.Y, cardW, cardH));
                ApplyRegion(BuildBubbleRegion(localBubble.X, localBubble.Y, localBubble.Width, localBubble.Height, edge));
            }, () =>
            {
                if (!_visible || !_collapsed) return;
                _bubbleRect = targetBubble;
                _currentRect = targetCard;
                ApplyRect(targetCard);
                PositionBubbleOverlay();
                ApplyBubbleShape();
                SaveBubbleDock();
            });
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:SnapBubbleToNearestEdge", ex);
        }
    }

    // ── 失焦自动收起 ──────────────────────────────────────────────────────

    private void BeginFocusWatch()
    {
        try
        {
            _foregroundAtExpand = GetForegroundWindow();
            _hadFocus = IsUsbWindowHandle(_foregroundAtExpand);
            _focusTimer.Start();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:BeginFocusWatch", ex);
        }
    }

    private void StopFocusWatch()
    {
        try { _focusTimer.Stop(); } catch { }
    }

    private void OnFocusTick()
    {
        try
        {
            if (!_visible || _collapsed)
            {
                StopFocusWatch();
                return;
            }

            if (_animating) return;

            var fg = GetForegroundWindow();
            if (IsUsbWindowHandle(fg))
            {
                _hadFocus = true;
                return;
            }

            // 本窗口拿到过前台后离开，或前台从插入时的窗口换到了别的窗口 → 收起
            if (_hadFocus || (fg != _foregroundAtExpand && fg != IntPtr.Zero))
            {
                CollapseAll();
                return;
            }

            // 插入时自动展开、还没被激活过：点的是原本就在前台的窗口时前景不变，只能靠鼠标判断
            if (IsMouseButtonDown() && !IsCursorInsideCard())
            {
                CollapseAll();
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbArrivalFlyoutWindow", "Views/UsbArrivalFlyoutWindow.xaml.cs:OnFocusTick", ex);
        }
    }

    private bool IsCursorInsideCard()
    {
        if (!GetCursorPos(out var p)) return false;
        var r = _currentRect;
        return p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;
    }

    private static bool IsMouseButtonDown() =>
        (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

    // ── 设备变化 / 弹出 ──────────────────────────────────────────────────

    private void OnEjectSettled()
    {
        if (!_visible) return;
        CloseSelf();
    }

    private void CancelCollapseTimer()
    {
        try { _collapseTimer.Stop(); } catch { }
    }
}
