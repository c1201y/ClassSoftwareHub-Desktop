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

    private Flyout? _confirmFlyout;

    private Flyout? _securityFlyout;

    private Flyout? _pptFlyout;

    private void ToggleVolume()
    {
        SuppressAutoCollapse = true;
        VolumeWindow.Toggle(VolumeWindow.Target.Volume, _edge);
    }

    private void ToggleBrightness()
    {
        SuppressAutoCollapse = true;
        VolumeWindow.Toggle(VolumeWindow.Target.Brightness, _edge);
    }

    private void EndHold(string id)
    {
        try { TeachingActions.End(id); }
        finally { SuppressAutoCollapse = false; }
    }

    private void ShowConfirmFlyout(Button? anchor, string title, string? body, string okText, Action onConfirm,
                                   Action? onClosed = null, bool dangerStyle = true)
    {
        try
        {
            HideConfirmFlyout();

            var panel = new Grid { Width = 300, RowSpacing = 12 };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var text = new StackPanel { Spacing = 4 };
            text.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            if (!string.IsNullOrWhiteSpace(body))
            {
                text.Children.Add(new TextBlock
                {
                    Text = body,
                    FontSize = 12,
                    Opacity = 0.78,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            Grid.SetRow(text, 0);
            panel.Children.Add(text);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
            };

            
            if (dangerStyle)
            {
                var cancel = new Button { Content = "取消", FontSize = 13, MinWidth = 76, Padding = new Thickness(0, 6, 0, 6) };
                cancel.Click += (_, _) => HideConfirmFlyout();
                buttons.Children.Add(cancel);
            }

            var danger = new Button { Content = okText, FontSize = 13, MinWidth = 88, Padding = new Thickness(0, 6, 0, 6) };
            if (dangerStyle)
            {
                
                var red = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C));
                var redHover = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xD1, 0x43, 0x35));
                var redPressed = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xA8, 0x22, 0x16));
                var white = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
                var clear = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
                danger.Resources["ButtonBackground"] = red;
                danger.Resources["ButtonBackgroundPointerOver"] = redHover;
                danger.Resources["ButtonBackgroundPressed"] = redPressed;
                danger.Resources["ButtonBackgroundDisabled"] = redPressed;
                danger.Resources["ButtonForeground"] = white;
                danger.Resources["ButtonForegroundPointerOver"] = white;
                danger.Resources["ButtonForegroundPressed"] = white;
                danger.Resources["ButtonBorderBrush"] = clear;
                danger.Resources["ButtonBorderBrushPointerOver"] = clear;
                danger.Resources["ButtonBorderBrushPressed"] = clear;
            }
            buttons.Children.Add(danger);

            Grid.SetRow(buttons, 1);
            panel.Children.Add(buttons);

            var flyout = new Flyout
            {
                ShouldConstrainToRootBounds = false,     
                Placement = ConfirmPlacement(),
                Content = panel,
            };
            flyout.Closed += (_, _) =>
            {
                if (ReferenceEquals(_confirmFlyout, flyout)) _confirmFlyout = null;
                SuppressAutoCollapse = false;            
                try { onClosed?.Invoke(); } catch (Exception ex) { Log("确认面板收尾失败: " + ex.Message); }

                
                
                CollapseAfterPopupsClosed();
            };
            danger.Click += (_, _) =>
            {
                
                
                try { onConfirm(); } catch (Exception ex) { Log("确认动作失败: " + ex.Message); }
                flyout.Hide();
            };

            _confirmFlyout = flyout;

            var target = (FrameworkElement?)anchor ?? Root;
            flyout.ShowAt(target, new FlyoutShowOptions { Placement = flyout.Placement });
            Log($"确认面板：原生 Flyout 已弹出（标题={title} 锚点={(target as FrameworkElement)?.Name} 方位={flyout.Placement}）");

            
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _ = System.Threading.Tasks.Task.Delay(20000).ContinueWith(_ =>
            {
                try
                {
                    queue?.TryEnqueue(() =>
                    {
                        if (ReferenceEquals(_confirmFlyout, flyout)) HideConfirmFlyout();
                    });
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Popups.cs:189", __ex); }
            });
        }
        catch (Exception ex)
        {
            Log("确认面板弹出失败: " + ex.Message);
            SuppressAutoCollapse = false;            
        }
    }

    private void HideConfirmFlyout()
    {
        try
        {
            var f = _confirmFlyout;
            _confirmFlyout = null;
            f?.Hide();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Popups.cs:207", __ex); }
    }

    private void ShowPptTouchFlyout(Button anchor)
    {
        try
        {
            HidePptTouchFlyout();
            HideSecurityFlyout();
            HideConfirmFlyout();

            var panel = new StackPanel { Width = 248, Spacing = 1 };

            void Header(string text) => panel.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12,
                Opacity = 0.7,
                Margin = new Thickness(12, 8, 12, 6),
            });

            
            
            void SwitchRow(string title, string note, bool initial, Func<bool, bool> apply)
            {
                var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = title, FontSize = 14 });
                text.Children.Add(new TextBlock
                {
                    Text = note,
                    FontSize = 11,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                });

                var toggle = new ToggleSwitch
                {
                    IsOn = initial,
                    MinWidth = 0,
                    OnContent = "",
                    OffContent = "",
                    VerticalAlignment = VerticalAlignment.Center,
                };

                
                
                var ready = false;
                toggle.Toggled += (_, _) =>
                {
                    if (!ready) return;

                    var actual = apply(toggle.IsOn);
                    if (actual == toggle.IsOn) return;

                    ready = false;
                    toggle.IsOn = actual;
                    ready = true;
                };
                ready = true;

                var row = new Grid { Margin = new Thickness(12, 4, 12, 6), ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(text, 0);
                Grid.SetColumn(toggle, 1);
                row.Children.Add(text);
                row.Children.Add(toggle);
                panel.Children.Add(row);
            }

            Header("PowerPoint 触控");
            SwitchRow("触控手势", "放映时轻点翻页、上下滑换页", PptTouchSwitch.GestureOn(), PptTouchSwitch.SetGesture);
            SwitchRow("长按菜单", "长按弹出本程序菜单，替代系统右键菜单", PptTouchSwitch.MenuOn(), PptTouchSwitch.SetMenu);

            var flyout = new Flyout
            {
                ShouldConstrainToRootBounds = false,     
                Placement = ConfirmPlacement(),
                Content = panel,
            };
            flyout.Closed += (_, _) =>
            {
                if (ReferenceEquals(_pptFlyout, flyout)) _pptFlyout = null;

                
                
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_confirmFlyout is not null) return;     
                    SuppressAutoCollapse = false;
                    CollapseAfterPopupsClosed();
                });
            };

            SuppressAutoCollapse = true;                
            _pptFlyout = flyout;
            flyout.ShowAt(anchor, new FlyoutShowOptions { Placement = flyout.Placement });
            Log("PPT 触控：菜单已弹出");
        }
        catch (Exception ex)
        {
            Log("PPT 触控菜单弹出失败: " + ex.Message);
            SuppressAutoCollapse = false;
        }
    }

    private void HidePptTouchFlyout()
    {
        try
        {
            var f = _pptFlyout;
            _pptFlyout = null;
            f?.Hide();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Popups.cs:321", __ex); }
    }

    private void ShowSecurityFlyout(Button anchor)
    {
        try
        {
            HideSecurityFlyout();
            HidePptTouchFlyout();
            HideConfirmFlyout();

            var panel = new StackPanel { Width = 216, Spacing = 1 };
            panel.Children.Add(new TextBlock
            {
                Text = "安全选项",
                FontSize = 12,
                Opacity = 0.7,
                Margin = new Thickness(12, 8, 12, 6),
            });

            void Item(string glyph, string text, Action act)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                row.Children.Add(new FontIcon
                {
                    Glyph = glyph,
                    FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                });

                
                var item = new Button
                {
                    Content = row,
                    MinHeight = 40,
                    Padding = new Thickness(12, 6, 12, 6),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                };
                item.Click += (_, _) =>
                {
                    HideSecurityFlyout();
                    try { act(); }
                    catch (Exception ex) { Log("安全选项执行失败: " + ex.Message); }
                };
                panel.Children.Add(item);
            }

            
            Item("\uE72E", "锁定电脑", () => TeachingActions.Begin("lock"));
            Item("\uE748", "切换用户", () => TeachingActions.Begin("switchuser"));
            
            Item("\uE7E8", "注销…", () => BeginLogout(anchor));

            var flyout = new Flyout
            {
                ShouldConstrainToRootBounds = false,     
                Placement = ConfirmPlacement(),
                Content = panel,
            };
            flyout.Closed += (_, _) =>
            {
                if (ReferenceEquals(_securityFlyout, flyout)) _securityFlyout = null;

                
                
                
                
                
                
                
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_confirmFlyout is not null) return;     
                    SuppressAutoCollapse = false;
                    CollapseAfterPopupsClosed();
                });
            };

            SuppressAutoCollapse = true;                
            _securityFlyout = flyout;
            flyout.ShowAt(anchor, new FlyoutShowOptions { Placement = flyout.Placement });
            Log("安全选项：菜单已弹出");
        }
        catch (Exception ex)
        {
            Log("安全选项菜单弹出失败: " + ex.Message);
            SuppressAutoCollapse = false;
        }
    }

    private void HideSecurityFlyout()
    {
        try
        {
            var f = _securityFlyout;
            _securityFlyout = null;
            f?.Hide();
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Popups.cs:428", __ex); }
    }

    private void BeginLogout(Button anchor)
    {
        var hint = TeachingActions.Begin("logout");
        if (string.IsNullOrEmpty(hint)) return;

        SuppressAutoCollapse = true;
        var lines = hint.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var title = lines.Length > 0 ? lines[0].Trim() : hint;
        var body = lines.Length > 1 ? lines[1].Trim() : null;

        ShowConfirmFlyout(anchor, title, body, "确定注销",
            () => TeachingActions.ConfirmPending("logout"), dangerStyle: true);
    }

    private static FlyoutPlacementMode ConfirmPlacement()
    {
        try
        {
            if (CurrentRect is { } r)
            {
                var work = AnchorInstance()?.WorkArea() ?? DisplayArea.Primary.WorkArea;
                var tol = 8 + (AnchorInstance() is { } w
                    ? (int)Math.Round(CollapsedGapDip * w.Scale())
                    : CollapsedGapDip);
                if (r.X <= work.X + tol) return FlyoutPlacementMode.Right;
                if (r.X + r.Width >= work.X + work.Width - tol) return FlyoutPlacementMode.Left;
                if (r.Y <= work.Y + tol) return FlyoutPlacementMode.Bottom;
                if (r.Y + r.Height >= work.Y + work.Height - tol) return FlyoutPlacementMode.Top;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Popups.cs:461", __ex); }
        return FlyoutPlacementMode.Right;
    }
}
