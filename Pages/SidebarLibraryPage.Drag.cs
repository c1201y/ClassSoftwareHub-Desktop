using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using ClassSoftwareHub.Desktop.Views.Picker;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.Storage;
using Windows.UI;

namespace ClassSoftwareHub.Desktop.Pages;

public sealed partial class SidebarLibraryPage
{
    private void BeginPress(object sender, PointerRoutedEventArgs e, string id, bool fromPreview)
    {
        if (_flying) return;
        if (InsideButton(e.OriginalSource)) return;
        if (sender is not FrameworkElement src) return;
        if (_swapping) return;

        Log($"按下 {id} 来源={(fromPreview ? "预览" : "模块库")} 行数={_tiles.Count} 设备={e.Pointer.PointerDeviceType}");

        _dragId = id;
        _dragFromPreview = fromPreview;
        _dragging = false;
        _armed = false;
        _holeSlot = -1;
        _hiddenRow = null;
        _dragSrcIndex = fromPreview ? _ids.IndexOf(id) : -1;
        _pressSource = src;
        _pointerId = e.Pointer.PointerId;
        _heldPointer = e.Pointer;
        _pressInRoot = e.GetCurrentPoint(WorkspaceRoot).Position;
        _maxMove = 0;

        _pageScrollOffset = PageScroll.VerticalOffset;

        var inSrc = e.GetCurrentPoint(src).Position;

        _srcW = src.ActualWidth;
        _srcH = src.ActualHeight;
        _grabRatio = new Point(
            _srcW > 1 ? Math.Clamp(inSrc.X / _srcW, 0, 1) : 0.5,
            _srcH > 1 ? Math.Clamp(inSrc.Y / _srcH, 0, 1) : 0.5);

        MeasureRowsTop();

        _isTouch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;

        if (_isTouch)
        {

            HintPress(true);
            _downAt = DateTime.UtcNow;
            _lastMoveAt = _downAt;
            ArmHoldTimer();
            return;
        }

        _armed = true;
        LockScroll();
        src.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnHoldTick(DispatcherQueueTimer sender, object args)
    {
        if (_dragId is null || _pressSource is null || _armed || _heldPointer is null)
        {
            sender.Stop();
            return;
        }

        if (_maxMove > TouchSlop)
        {
            Log($"触摸闸门：手指已移动 {_maxMove:F0}px -> 判定为滚动，放弃拖 {_dragId}");
            sender.Stop();
            CancelPress();
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _downAt).TotalMilliseconds < TouchHoldMs) return;

        var still = (now - _lastMoveAt).TotalMilliseconds >= TouchStillMs;
        if (!still && (now - _downAt).TotalMilliseconds < TouchHoldMaxMs) return;

        sender.Stop();
        _armed = true;
        LockScroll();

        try { _pressSource.CancelDirectManipulations(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:769", __ex); }
        try { _pressSource.CapturePointer(_heldPointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:770", __ex); }
        Log($"触摸闸门到点 -> 接管 {_dragId}");
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId is null || e.Pointer.PointerId != _pointerId) return;
        if (_armed) return;

        var p = e.GetCurrentPoint(WorkspaceRoot).Position;
        var d = Math.Abs(p.X - _pressInRoot.X) + Math.Abs(p.Y - _pressInRoot.Y);
        if (d > _maxMove + StillSlop)
        {
            _maxMove = d;
            _lastMoveAt = DateTime.UtcNow;
        }

        if (_isTouch && _maxMove > TouchSlop) CancelPress();
    }

    private void CancelPress()
    {
        _holdTimer?.Stop();
        HintPress(false);
        _dragId = null;
        _dragging = false;
        _armed = false;
        _pressSource = null;
        _heldPointer = null;
        _holeSlot = -1;
        _dragSrcIndex = -1;
        _maxMove = 0;
    }

    private void HintPress(bool on)
    {
        if (_pressSource is null) return;
        _pressSource.Opacity = on ? 0.75 : 1;
    }

    private void ArmHoldTimer()
    {
        _holdTimer ??= DispatcherQueue.CreateTimer();
        _holdTimer.Interval = TimeSpan.FromMilliseconds(GateTickMs);
        _holdTimer.IsRepeating = true;
        _holdTimer.Tick -= OnHoldTick;
        _holdTimer.Tick += OnHoldTick;
        _holdTimer.Start();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId is null || e.Pointer.PointerId != _pointerId) return;
        if (!_armed) return;

        var inRoot = e.GetCurrentPoint(WorkspaceRoot).Position;
        if (!_dragging)
        {
            if (Math.Abs(inRoot.X - _pressInRoot.X) + Math.Abs(inRoot.Y - _pressInRoot.Y) < DragSlop) return;

            _dragging = true;
            if (_dragFromPreview) HideSourceRow();
            else if (_pressSource is not null) _pressSource.Opacity = 0.45;
            ShowGhost();
        }

        e.Handled = true;
        _pointerInLayer = e.GetCurrentPoint(DragLayer).Position;
        PlaceGhost();

        var inStrip = e.GetCurrentPoint(PreviewStrip).Position;
        var inside = inStrip.X >= 0 && inStrip.Y >= 0
                     && inStrip.X <= PreviewStrip.ActualWidth && inStrip.Y <= PreviewStrip.ActualHeight;

        UpdateHole(inside ? SlotFromPointer(e.GetCurrentPoint(PreviewPanel).Position.Y) : -1);

        if (!_dragFromPreview) MorphGhost(inside);

        if (!inside && _dragFromPreview)
        {
            var overLib = IsOverLibrary(e.GetCurrentPoint(WorkspaceRoot).Position);
            RemoveHintText.Text = overLib ? "松手即从侧边栏移除" : "松手取消，卡片回到原位";
            RemoveHintIcon.Glyph = overLib ? "\uE74D" : "\uE711";
            RemoveHint.Visibility = Visibility.Visible;
        }
        else
        {
            RemoveHint.Visibility = Visibility.Collapsed;
        }
    }

    private void HideSourceRow()
    {
        if (_dragSrcIndex < 0 || _dragSrcIndex >= _tiles.Count) return;

        _hiddenRow = _tiles[_dragSrcIndex];
        _hiddenRow.Opacity = 0;
        _hiddenRow.Height = 0;

        _holeSlot = _dragSrcIndex;
        ApplyRowOffsets(animate: false);
        AnimatePad();
        ShowHole();
    }

    private void RestoreHiddenRow()
    {
        if (_hiddenRow is not null)
        {
            _hiddenRow.Height = TileH;
            _hiddenRow.Opacity = 1;
            _hiddenRow = null;
        }
        foreach (var t in _tiles)
        {
            CancelTween(t);
            SetRowShift(t, 0);
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId is null || e.Pointer.PointerId != _pointerId) return;

        if (!_armed)
        {

            var tapId = _dragId;
            var tapFromPreview = _dragFromPreview;
            CancelPress();
            if (!tapFromPreview) AddToEnd(tapId);
            return;
        }

        var id = _dragId;
        var fromPreview = _dragFromPreview;
        var dragged = _dragging;

        var src = _pressSource;
        var homeRow = _hiddenRow;
        var homeIndex = _dragSrcIndex;

        var inStrip = e.GetCurrentPoint(PreviewStrip).Position;
        var inside = inStrip.X >= 0 && inStrip.Y >= 0
                     && inStrip.X <= PreviewStrip.ActualWidth && inStrip.Y <= PreviewStrip.ActualHeight;

        var index = inside
            ? InsertIndexFromSlot(SlotFromPointer(e.GetCurrentPoint(PreviewPanel).Position.Y))
            : -1;

        var overLibrary = !inside && IsOverLibrary(e.GetCurrentPoint(WorkspaceRoot).Position);

        _ending = true;
        (_pressSource as UIElement)?.ReleasePointerCapture(e.Pointer);
        _ending = false;

        if (!dragged)
        {
            EndDrag();
            if (!fromPreview) AddToEnd(id);
            return;
        }

        if (inside && index >= 0)
        {
            var slotPt = _hole is not null ? LayerPoint(_hole) : LayerPoint(PreviewStrip);
            EndDrag(keepGhost: true);
            FlyGhost(slotPt, TileW, TileH, () =>
            {

                HideHole();
                MoveTo(id, index);
            });
            return;
        }

        if (fromPreview && overLibrary)
        {
            var cardEl = LibraryCardEl(id);
            var to = cardEl is not null ? LayerPoint(cardEl) : LayerPoint(LibraryPanel);
            var (cw, ch) = CardSize();

            EndDrag(keepGhost: true);
            FlyGhost(to, cw, ch, () =>
            {

                HideHole();
                RestoreHiddenRow();
                _ids.Remove(id);
                Save();
                Refresh();
            });
            return;
        }

        var homeEl = fromPreview ? (homeRow as FrameworkElement) : LibraryCardEl(id);
        var back = homeEl is not null ? LayerPoint(homeEl) : LayerPoint(WorkspaceRoot);
        var (bw, bh) = fromPreview ? (TileW, TileH) : CardSize();

        if (fromPreview && homeIndex >= 0)
        {
            UpdateHole(VisibleIndex(homeIndex));
            if (_hole is not null) back = LayerPoint(_hole);
        }

        EndDrag(keepGhost: true);
        FlyGhost(back, bw, bh, () =>
        {

            HideHole();
            if (fromPreview && homeIndex >= 0) RestoreHiddenRow();
            if (src is not null) src.Opacity = 1;
            Refresh();
        });
    }

    private void CancelDrag()
    {
        if (_dragId is null || _ending) return;
        Log($"拖动被打断（{_dragId}）—— 滚动锁扣到手指抬起");
        var midDrag = _dragging;
        EndDrag(keepScrollLocked: midDrag);
        if (midDrag) _latchScroll = true;
        Refresh();
    }

    private void EndDrag(bool keepScrollLocked = false, bool keepGhost = false)
    {
        _holdTimer?.Stop();
        HintPress(false);
        if (!keepGhost)
        {
            HideGhost();
            RestoreHiddenRow();
            HideHole();
            if (_pressSource is not null) _pressSource.Opacity = 1;
        }
        RemoveHint.Visibility = Visibility.Collapsed;

        if (_armed)
        {
            if (keepScrollLocked)
            {

                PageScroll.ChangeView(null, _pageScrollOffset, null, true);
            }
            else
            {
                UnlockScroll();
            }
        }

        _dragId = null;
        _dragging = false;
        _armed = false;
        _pressSource = null;
        _heldPointer = null;
        _dragSrcIndex = -1;
        _maxMove = 0;

    }

    private void HideHole()
    {
        _holeSlot = -1;
        if (_hole is not null) FadeElement(_hole, 0, 90);
        AnimatePad();
    }

    private void LockScroll()
    {
        PageScroll.VerticalScrollMode = ScrollMode.Disabled;
        PageScroll.HorizontalScrollMode = ScrollMode.Disabled;
    }

    private void UnlockScroll()
    {
        _latchScroll = false;
        PageScroll.VerticalScrollMode = ScrollMode.Auto;
        PageScroll.HorizontalScrollMode = ScrollMode.Auto;
        PageScroll.ChangeView(null, _pageScrollOffset, null, true);
    }

    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e) => ReleaseScrollLatch();

    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e) => ReleaseScrollLatch();

    private void ReleaseScrollLatch()
    {
        if (!_latchScroll) return;
        Log("手指抬起 -> 放开滚动锁");
        UnlockScroll();
    }
}
