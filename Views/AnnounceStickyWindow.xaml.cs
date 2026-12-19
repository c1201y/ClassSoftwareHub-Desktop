using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 喊话桌面便签（表2-1）：把一条喊话钉在桌面上，默认右上角、置顶，可移动 / 缩放 / 贴边隐藏 / 关闭。
///
/// <para>
/// ⛔ 拖动是自己算的，不靠 <c>SetTitleBar</c>：这个窗没有标题栏，
/// 而 <c>SetTitleBar</c> 指定的区域里按钮会收不到点击（要么再动非客户区命中，要么放弃拖动）。
/// 这里用 Pointer 抓取 + <see cref="AppWindow.Move"/>，位置单位是物理像素，所以要乘 DPI 缩放。
/// </para>
/// <para>
/// ⛔ 收进屏幕边缘时不改窗口大小，只把窗口**挪到大部分出屏**的位置（留 6px）——
/// 改大小会让用户原本调好的尺寸被破坏，下次展开还得猜。
/// </para>
/// </summary>
public sealed partial class AnnounceStickyWindow : Window
{
    private static AnnounceStickyWindow? _current;

    private const int DefaultWidth = 360;
    private const int DefaultHeight = 240;
    private const int EdgeGap = 24;
    private const int PeekWidth = 6;
    private const int DockThreshold = 8;

    private AppWindow? _app;
    private OverlappedPresenter? _presenter;

    private bool _dragging;
    private Point _dragStartDip;
    private PointInt32 _dragStartPos;
    private double _scale = 1;

    private bool _hidden;
    private PointInt32 _expandedPos;

    public static void Show(AnnounceMessage msg)
    {
        if (_current is not null)
        {
            try
            {
                // 已经钉着一张：换内容并叫回前台，不再开第二张
                _current.SetContent(msg);
                _current.Activate();
                return;
            }
            catch
            {
                _current = null;   // 已销毁但字段没清
            }
        }

        var window = new AnnounceStickyWindow(msg);
        _current = window;
        window.Start();
    }

    /// <summary>退出程序时一并关掉，别留一个浮窗吊住进程。</summary>
    public static void CloseForExit()
    {
        try { _current?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("AnnounceStickyWindow", "Views/AnnounceStickyWindow.xaml.cs:73", __ex); }
        _current = null;
    }

    private AnnounceStickyWindow(AnnounceMessage msg)
    {
        InitializeComponent();
        Title = "喊话便签";
        SetContent(msg);
    }

    private void Start()
    {
        try
        {
            ThemeHost.Apply(Root);

            _app = AppWindow;
            _app.Resize(new SizeInt32(DefaultWidth, DefaultHeight));

            var area = DisplayArea.GetFromWindowId(_app.Id, DisplayAreaFallback.Primary).WorkArea;
            _app.Move(new PointInt32(
                area.X + area.Width - DefaultWidth - EdgeGap,
                area.Y + EdgeGap));

            _presenter = _app.Presenter as OverlappedPresenter;
            if (_presenter is not null)
            {
                // 有边框、无标题栏：边框把系统缩放留给用户，标题栏换我们这条工具条
                _presenter.SetBorderAndTitleBar(true, false);
                _presenter.IsResizable = true;
                _presenter.IsMaximizable = false;
                _presenter.IsMinimizable = false;
                _presenter.IsAlwaysOnTop = true;
            }

            PinButton.IsChecked = true;

            Closed += (_, _) =>
            {
                if (ReferenceEquals(_current, this)) _current = null;
            };

            // 收进边缝后，鼠标碰到露出来的那一条就展开
            Root.PointerEntered += (_, _) => ExpandIfHidden();

            Activate();
        }
        catch (Exception ex)
        {
            AppLog.Exception("announce", ex, "打开喊话便签");
        }
    }

    private void SetContent(AnnounceMessage msg)
    {
        if (msg is null) return;

        BodyText.Text = msg.Text ?? "";

        var when = msg.Ts > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(msg.Ts).ToLocalTime().ToString("MM-dd HH:mm")
            : DateTimeOffset.Now.ToString("MM-dd HH:mm");

        var from = (msg.From ?? "").Trim();
        MetaText.Text = from.Length > 0 ? from + "　" + when : when;
    }

    // ── 工具条 ────────────────────────────────────────────────

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (_presenter is null) return;
        _presenter.IsAlwaysOnTop = PinButton.IsChecked == true;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        try { Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("AnnounceStickyWindow", "Views/AnnounceStickyWindow.xaml.cs:151", __ex); }
    }

    // ── 拖动 ──────────────────────────────────────────────────

    private void DragBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_app is null) return;
        if (!e.GetCurrentPoint(DragBar).Properties.IsLeftButtonPressed) return;

        // 工具条上的按钮要让它们自己收点击，不然按「置顶」会顺手把窗口拖走
        if (HitsButton(e.OriginalSource)) return;

        if (_hidden) ExpandIfHidden();

        _scale = Root.XamlRoot?.RasterizationScale ?? 1;
        _dragStartDip = e.GetCurrentPoint(Root).Position;
        _dragStartPos = _app.Position;
        _dragging = true;

        DragBar.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void DragBar_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || _app is null) return;

        var pos = e.GetCurrentPoint(Root).Position;
        var dx = (int)Math.Round((pos.X - _dragStartDip.X) * _scale);
        var dy = (int)Math.Round((pos.Y - _dragStartDip.Y) * _scale);

        _app.Move(new PointInt32(_dragStartPos.X + dx, _dragStartPos.Y + dy));
        e.Handled = true;
    }

    private void DragBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;

        _dragging = false;
        try { DragBar.ReleasePointerCapture(e.Pointer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("AnnounceStickyWindow", "Views/AnnounceStickyWindow.xaml.cs:192", __ex); }

        DockIfTouchingEdge();
    }

    private static bool HitsButton(object? source)
    {
        var node = source as DependencyObject;
        while (node is not null)
        {
            if (node is ButtonBase) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    // ── 贴边隐藏 ──────────────────────────────────────────────

    private void DockIfTouchingEdge()
    {
        if (_app is null) return;

        var area = DisplayArea.GetFromWindowId(_app.Id, DisplayAreaFallback.Primary).WorkArea;
        var pos = _app.Position;
        var size = _app.Size;

        var right = area.X + area.Width;

        if (pos.X + size.Width >= right - DockThreshold)
        {
            _expandedPos = new PointInt32(right - size.Width - EdgeGap, pos.Y);
            HideToEdge(right - PeekWidth, pos.Y);
        }
        else if (pos.X <= area.X + DockThreshold)
        {
            _expandedPos = new PointInt32(area.X + EdgeGap, pos.Y);
            HideToEdge(area.X, pos.Y);
        }
        else
        {
            _hidden = false;
        }
    }

    private void HideToEdge(int x, int y)
    {
        if (_app is null) return;

        _hidden = true;
        _app.Move(new PointInt32(x, y));
    }

    private void ExpandIfHidden()
    {
        if (!_hidden || _app is null) return;

        _hidden = false;
        _app.Move(_expandedPos);
    }
}
