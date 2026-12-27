using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Usb;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using Windows.Foundation;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 「U 盘工具」页（2026-12-26 三改）：仅保留设置 + USB 接口位置选择。
/// 插入 U 盘时的设备信息、最近文档与安全弹出都在各设备的浮窗（<see cref="Views.UsbArrivalFlyoutWindow"/>）里；
/// 端口防撞提醒的流光与卡片则从本页选定的接口位置弹出。
/// </summary>
public sealed partial class UsbToolPage : Page
{
    private const double PickerMaxWidth = 640;
    private const double PickerMaxHeight = 330;
    private const uint SpiGetDeskWallpaper = 0x0073;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    /// <summary>
    /// ⚠️ 构造期给 ToggleSwitch / ComboBox 设初值会触发事件，那一刻设置还没铺好，
    ///    回写会把存档冲成默认值 —— 铺完初值再放行（跟 EasiNoteGuardPage 同一个套路）。
    /// </summary>
    private bool _ready;

    private string _portEdge = "bottom";
    private double _portRatio = 0.84;
    private bool _portDragging;
    private bool _portDirty;
    private bool _wallpaperTried;

    public UsbToolPage()
    {
        InitializeComponent();

        var s = App.Settings.Current;
        FlyoutSwitch.IsOn = s.UsbFlyoutEnabled;
        RecentSwitch.IsOn = s.UsbRecentFilesEnabled;
        BubbleSizeBox.SelectedIndex = s.UsbBubbleSize switch
        {
            "large" => 2,
            "medium" => 1,
            _ => 0,
        };

        PortReminderSwitch.IsOn = s.UsbPortReminderEnabled;

        var port = UsbPortPositions.Parse(s.UsbPortPosition);
        _portEdge = port.Edge;
        _portRatio = port.Ratio;
        PortPositionText.Text = port.DisplayText;

        WallpaperImage.ImageOpened += (_, _) => WallpaperLayer.Visibility = Visibility.Visible;
        WallpaperImage.ImageFailed += (_, _) => WallpaperLayer.Visibility = Visibility.Collapsed;

        UpdateRecentEnabledHint();
        Loaded += (_, _) =>
        {
            LayoutPortPicker();
            LoadWallpaper();
        };

        _ready = true;
    }

    private void PortReminderSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.Current.UsbPortReminderEnabled = PortReminderSwitch.IsOn;
        App.Settings.Save();

        // 关掉时立刻收掉正在播放的提醒与流光
        Views.UsbPortReminder.ApplyEnabled(PortReminderSwitch.IsOn);
    }

    // ── 壁纸底图 ──────────────────────────────────────────────────────────

    /// <summary>读取当前桌面壁纸铺在屏幕轮廓里，方便对照真实桌面确认接口在哪个边、哪个位置。</summary>
    private void LoadWallpaper()
    {
        if (_wallpaperTried) return;
        _wallpaperTried = true;

        try
        {
            var path = ReadWallpaperPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            var bmp = new BitmapImage { DecodePixelWidth = (int)PickerMaxWidth };
            bmp.UriSource = new Uri(path);
            WallpaperImage.Source = bmp;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbToolPage", "Pages/UsbToolPage.xaml.cs:LoadWallpaper", ex);
        }
    }

    private static string ReadWallpaperPath()
    {
        try
        {
            var sb = new StringBuilder(600);
            if (SystemParametersInfoW(SpiGetDeskWallpaper, (uint)sb.Capacity, sb, 0) && sb.Length > 0)
                return sb.ToString();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbToolPage", "Pages/UsbToolPage.xaml.cs:ReadWallpaperPath", ex);
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            return key?.GetValue("WallPaper") as string ?? "";
        }
        catch
        {
            return "";
        }
    }

    private void FlyoutSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.Current.UsbFlyoutEnabled = FlyoutSwitch.IsOn;
        App.Settings.Save();
        UpdateRecentEnabledHint();

        // 立刻生效：关掉连贴边气泡一起隐藏，打开则立即显示已接入 U 盘的气泡
        Views.UsbArrivalFlyoutWindow.ApplyEnabled(FlyoutSwitch.IsOn);
    }

    private void RecentSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Settings.Current.UsbRecentFilesEnabled = RecentSwitch.IsOn;
        App.Settings.Save();
    }

    private void BubbleSizeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;

        var value = BubbleSizeBox.SelectedIndex switch
        {
            2 => "large",
            1 => "medium",
            _ => "small",
        };

        if (App.Settings.Current.UsbBubbleSize == value) return;
        App.Settings.Current.UsbBubbleSize = value;
        App.Settings.Save();

        Views.UsbArrivalFlyoutWindow.ApplyBubbleSize();
    }

    /// <summary>浮窗关掉时「查看最近文档」「气泡大小」没有作用场景，置灰表示暂不生效（值保留，不清空）。</summary>
    private void UpdateRecentEnabledHint()
    {
        RecentSwitch.IsEnabled = FlyoutSwitch.IsOn;
        BubbleSizeBox.IsEnabled = FlyoutSwitch.IsOn;
    }

    // ── USB 接口位置选择器 ────────────────────────────────────────────────

    /// <summary>按当前屏幕宽高比画屏幕轮廓（矩形），保证不超出最大占位。</summary>
    private void LayoutPortPicker()
    {
        try
        {
            var bounds = DisplayArea.Primary.OuterBounds;
            double sw = Math.Max(1, bounds.Width);
            double sh = Math.Max(1, bounds.Height);
            var scale = Math.Min(PickerMaxWidth / sw, PickerMaxHeight / sh);
            var w = Math.Max(120, Math.Round(sw * scale));
            var h = Math.Max(80, Math.Round(sh * scale));

            PortPickerFrame.Width = w;
            PortPickerFrame.Height = h;
            PortPickerCanvas.Width = w;
            PortPickerCanvas.Height = h;
            ScreenOutline.Width = w;
            ScreenOutline.Height = h;

            UpdatePortMarker();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("UsbToolPage", "Pages/UsbToolPage.xaml.cs:LayoutPortPicker", ex);
        }
    }

    private void UpdatePortMarker()
    {
        var w = PortPickerFrame.Width;
        var h = PortPickerFrame.Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 0 || h <= 0) return;

        double x, y;
        switch (_portEdge)
        {
            case "left":
                x = 0;
                y = _portRatio * h;
                break;
            case "right":
                x = w;
                y = _portRatio * h;
                break;
            case "top":
                x = _portRatio * w;
                y = 0;
                break;
            default:
                x = _portRatio * w;
                y = h;
                break;
        }

        Canvas.SetLeft(PortMarker, x - PortMarker.Width / 2);
        Canvas.SetTop(PortMarker, y - PortMarker.Height / 2);

        PortPositionText.Text = new UsbPortLocation(_portEdge, _portRatio).DisplayText;
    }

    /// <summary>点击 / 拖动时把点吸到最近的屏幕边缘并投影到边上。</summary>
    private void ApplyPortPoint(Point p)
    {
        var w = PortPickerFrame.ActualWidth > 0 ? PortPickerFrame.ActualWidth : PortPickerFrame.Width;
        var h = PortPickerFrame.ActualHeight > 0 ? PortPickerFrame.ActualHeight : PortPickerFrame.Height;
        if (w <= 0 || h <= 0) return;

        var x = Math.Clamp(p.X, 0, w);
        var y = Math.Clamp(p.Y, 0, h);

        var dl = x;
        var dr = w - x;
        var dt = y;
        var db = h - y;

        string edge;
        double ratio;
        if (dl <= dr && dl <= dt && dl <= db)
        {
            edge = "left";
            ratio = y / h;
        }
        else if (dr <= dt && dr <= db)
        {
            edge = "right";
            ratio = y / h;
        }
        else if (dt <= db)
        {
            edge = "top";
            ratio = x / w;
        }
        else
        {
            edge = "bottom";
            ratio = x / w;
        }

        if (edge == _portEdge && Math.Abs(ratio - _portRatio) < 0.0005) return;

        _portEdge = edge;
        _portRatio = Math.Clamp(ratio, 0.0, 1.0);
        _portDirty = true;
        UpdatePortMarker();
    }

    private void SavePortPosition()
    {
        if (!_portDirty) return;
        _portDirty = false;

        App.Settings.Current.UsbPortPosition = UsbPortPositions.Format(_portEdge, _portRatio);
        App.Settings.Save();
    }

    private void PortPicker_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement u)
        {
            try { u.CapturePointer(e.Pointer); } catch { }
        }
        _portDragging = true;
        ApplyPortPoint(e.GetCurrentPoint(PortPickerFrame).Position);
        e.Handled = true;
    }

    private void PortPicker_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_portDragging) return;
        ApplyPortPoint(e.GetCurrentPoint(PortPickerFrame).Position);
        e.Handled = true;
    }

    private void PortPicker_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_portDragging) return;
        _portDragging = false;
        try { if (sender is UIElement u) u.ReleasePointerCapture(e.Pointer); } catch { }
        SavePortPosition();
        e.Handled = true;
    }

    private void PortPicker_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_portDragging) return;
        _portDragging = false;
        SavePortPosition();
    }
}
