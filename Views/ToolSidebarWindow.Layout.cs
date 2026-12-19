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

    private const int CollapsedThicknessDip = 20;        

    private const int CollapsedLengthDip = 110;          

    private const int CollapsedCompactThicknessDip = 12; 

    private const int CollapsedCompactLengthDip = 72;    

    private const int CollapsedEdgeGapDip = 6;

    private const int MaxCollapsedGapDip = 24;

    private static int CollapsedGapDip
    {
        get
        {
            try
            {
                var v = App.Settings.Current.SidebarCollapsedGap;
                return v < 0 ? 0 : v > MaxCollapsedGapDip ? MaxCollapsedGapDip : v;
            }
            catch
            {
                return CollapsedEdgeGapDip;
            }
        }
    }

    private const int PanelThicknessDip = 92;       

    private const int PanelLengthDip = 450;         

    private const int PanelThicknessFlatDip = 112;  

    private const int PanelLengthFlatDip = 470;     

    public const double MinHeightRatio = 0.45;

    public const double MaxHeightRatio = 0.95;

    public const double DefaultHeightRatio = 0.75;

    private static double SingleColumnMaxHeightRatio
    {
        get
        {
            try
            {
                var v = App.Settings.Current.SidebarHeightRatio;
                
                if (double.IsNaN(v) || v <= 0) return DefaultHeightRatio;
                return Math.Clamp(v, MinHeightRatio, MaxHeightRatio);
            }
            catch
            {
                return DefaultHeightRatio;
            }
        }
    }

    private static bool HeightAuto
    {
        get
        {
            try { return App.Settings.Current.SidebarHeightAuto; }
            catch { return true; }
        }
    }

    private const int FooterBaseDip = 94;

    private static int FooterDipFor(int visible) =>
        visible <= 0 ? 0 : (int)Math.Round(FooterBaseDip * visible / 5.0);

    private const int PanelThicknessFlatBareDip = 72;

    private const int FooterFlatButtonWidthDip = 104;   

    private const int FooterFlatSpacingDip = 8;         

    private const int FlatRowPadDip = 24;               

    private string Edge => _edge;

    private bool IsFlat => _edge is "top" or "bottom";

    private static bool CompactCollapsed =>
        string.Equals(App.Settings.Current.SidebarDensity, "compact", StringComparison.OrdinalIgnoreCase);

    private static bool CompactBody
    {
        get
        {
            var v = App.Settings.Current.SidebarExpandedDensity;
            if (string.Equals(v, "compact", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(v, "standard", StringComparison.OrdinalIgnoreCase)) return false;
            return CompactCollapsed;
        }
    }

    private int Columns => IsFlat ? 1 : (App.Settings.Current.SidebarColumns == 3 ? 3 : 1);

    private static int BarWidth => CompactBody ? 58 : PanelThicknessDip;

    /// <summary>
    /// 快捷应用栏摆在工具上方（贴左右边时才有效）。对应「侧边布局」里的
    /// 「快捷应用位置：工具左侧 / 工具上方」。
    /// </summary>
    private bool PinnedAbove =>
        !IsFlat && string.Equals(App.Settings.Current.SidebarPinnedPosition, "top", StringComparison.OrdinalIgnoreCase);

    /// <summary>是否真的有一栏快捷应用要显示（模块还在列表里、且至少有一个应用）。</summary>
    private static bool HasPinnedApps
    {
        get
        {
            var settings = App.Settings.Current;
            if ((settings.PinnedApps?.Count ?? 0) == 0) return false;

            return (settings.SidebarModuleIds ?? Array.Empty<string>())
                .Any(id => SidebarModules.Find(id)?.Kind == SidebarModuleKinds.Pinned);
        }
    }

    /// <summary>
    /// 软件栏额外占的宽度：只有「贴左右边 + 软件栏在左」时才另起一列。
    /// 摆在上方或横条时都跟工具同宽，不再加宽面板。
    /// </summary>
    private int SoftwareBarWidth
    {
        get
        {
            if (!HasPinnedApps) return 0;
            if (IsFlat || PinnedAbove) return 0;

            return CellWidth + 1;   // +1 是右侧分隔线
        }
    }

    private static int CellWidth => BarWidth - 12;

    private static int ToolButtonH => CompactBody ? 40 : 52;

    private static double ToolIcon => CompactBody ? 16 : 20;

    private static double ToolLabel => CompactBody ? 9.5 : 11;

    private static int ToolGap => CompactBody ? 2 : 3;

    private static int FooterButtonH => CompactBody ? 36 : 44;

    private static int FlatMinLength => CompactBody ? 380 : PanelLengthFlatDip;

    /// <summary>横条模式的高度上限。实际高度由内容量出来，这个只是封顶。</summary>
    private const int FlatMaxThicknessDip = 240;

    /// <summary>「应用在工具上方」最多占三行，再多在栏内滚动。</summary>
    private const int TopSoftwareMaxRows = 3;

    private static bool IsFreeMode => App.Settings.Current.SidebarMode == "free";

    private static bool IsDual => !IsFreeMode && App.Settings.Current.SidebarEdge == "both";

    private void ApplyPanelBrush(bool opaque = false)
    {
        var solid = opaque;
        var dark = Root.ActualTheme == ElementTheme.Dark;
        Panel.Background = new SolidColorBrush(solid
            ? (dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32)
                    : Windows.UI.Color.FromArgb(255, 243, 243, 243))
            : (dark ? Windows.UI.Color.FromArgb(95, 20, 20, 20)
                    : Windows.UI.Color.FromArgb(110, 255, 255, 255)));
    }

    // 过渡期强制不透明的渲染回调：存字段，触发完/关窗时可成对摘掉（2026-12-19，清单 03）。
    private EventHandler<object>? _opaqueHoldHandler;

    private void HoldOpaqueForTransition(int frames = 8)
    {
        ApplyPanelBrush(opaque: true);
        try
        {
            ReleaseOpaqueHold();
            var left = frames;
            EventHandler<object>? handler = null;
            handler = (_, _) =>
            {
                if (left-- > 0) return;
                try { Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= handler!; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Layout.cs:240", __ex); }
                if (ReferenceEquals(_opaqueHoldHandler, handler)) _opaqueHoldHandler = null;
                ApplyPanelBrush();
            };
            _opaqueHoldHandler = handler;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += handler;
        }
        catch
        {
            ApplyPanelBrush();       
        }
    }

    /// <summary>摘掉过渡期不透明回调（可重复调用）。</summary>
    private void ReleaseOpaqueHold()
    {
        if (_opaqueHoldHandler is null) return;
        try { Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _opaqueHoldHandler; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Layout.cs:257", __ex); }
        _opaqueHoldHandler = null;
    }

    private void ResetPanelOpacity() => SetPanelOpacity(1f);

    private void SetPanelOpacity(float value)
    {
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(Panel);
            visual.StopAnimation("Opacity");
            visual.Opacity = value;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Layout.cs:271", __ex); }
    }

    private void FadePanelToOpaque(double ms)
    {
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(Panel);
            var compositor = visual.Compositor;
            visual.StopAnimation("Opacity");

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.2f, 0f), new Vector2(0f, 1f)));      
            fade.Duration = TimeSpan.FromMilliseconds(ms);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception ex)
        {
            Log("抓手淡入失败: " + ex.Message);
            ResetPanelOpacity();                            
        }
    }

    private void ReassertCollapsed()
    {
        try
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (_expanded || _appWindow is null) return;

                    
                    
                    
                    if (_slideFrame is not null) return;

                    
                    
                    var size = CollapsedSize();
                    var pos = EdgePosition(size.Width, size.Height);
                    var now = _appWindow.Size;
                    var at = _appWindow.Position;
                    if (now.Width == size.Width && now.Height == size.Height
                        && Math.Abs(at.X - pos.X) <= 2 && Math.Abs(at.Y - pos.Y) <= 2) return;

                    Log("兜底落位：尺寸/位置没对上，纠一次");
                    _appWindow.MoveAndResize(new RectInt32(pos.X, pos.Y, size.Width, size.Height));
                    ApplyRoundRegion(size);
                }
                catch (Exception ex)
                {
                    Log("兜底落位失败: " + ex.Message);
                }
            });
        }
        catch (Exception ex)
        {
            // 窗口正在关闭时 DispatcherQueue 可能已停，排队失败属预期，不往外抛。
            Log("兜底落位排队失败: " + ex.Message);
        }
    }

    private static Windows.UI.Color AccentColor() =>
        new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);

    /// <summary>
    /// 切换 BodyArea 的行列归属。四种形态共用一块 Grid，只改坐标与行列数，
    /// 不搬运控件，避免滚动位置和焦点丢失（2026-11-22）。
    /// </summary>
    private void ApplyBodyLayout()
    {
        var flat = IsFlat;
        var above = !flat && PinnedAbove && HasPinnedApps;

        // 竖排时工具那行吃掉剩余高度；横条时整条高度由内容决定。
        ToolsRow.Height = flat ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        BodyArea.RowSpacing = flat || above ? 3 : 0;
        BodyArea.ColumnSpacing = 0;

        if (flat)
        {
            Place(ToolsScroll, row: 0, col: 0, rowSpan: 1, colSpan: 2);
            Place(SoftwarePane, row: 1, col: 0, rowSpan: 1, colSpan: 2);
            Place(Sep, row: 2, col: 0, rowSpan: 1, colSpan: 2);
            Place(FooterStack, row: 3, col: 0, rowSpan: 1, colSpan: 2);
            SetPaneDivider(new Thickness(0));   // 下面紧跟分隔线，不再多画一条
            return;
        }

        if (above)
        {
            Place(SoftwarePane, row: 0, col: 0, rowSpan: 1, colSpan: 2);
            Place(ToolsScroll, row: 1, col: 0, rowSpan: 1, colSpan: 2);
            Place(Sep, row: 2, col: 0, rowSpan: 1, colSpan: 2);
            Place(FooterStack, row: 3, col: 0, rowSpan: 1, colSpan: 2);
            SetPaneDivider(new Thickness(0, 0, 0, 1));
            return;
        }

        // 竖排·软件栏在左：左列从工具上方一直贯穿到操作按钮下方。
        Place(SoftwarePane, row: 1, col: 0, rowSpan: 3, colSpan: 1);
        Place(ToolsScroll, row: 1, col: 1, rowSpan: 1, colSpan: 1);
        Place(Sep, row: 2, col: 1, rowSpan: 1, colSpan: 1);
        Place(FooterStack, row: 3, col: 1, rowSpan: 1, colSpan: 1);
        SetPaneDivider(new Thickness(0, 0, 1, 0));

        static void Place(FrameworkElement el, int row, int col, int rowSpan, int colSpan)
        {
            Grid.SetRow(el, row);
            Grid.SetColumn(el, col);
            Grid.SetRowSpan(el, rowSpan);
            Grid.SetColumnSpan(el, colSpan);
        }
    }

    private void SetPaneDivider(Thickness thickness) => SoftwarePane.BorderThickness = thickness;

    private void ApplyEdgeLayout()
    {
        try
        {
            var edge = Edge;
            var flat = edge is "top" or "bottom";

            
            
            
            GripStack.Orientation = flat ? Orientation.Horizontal : Orientation.Vertical;
            var gripLong = CompactCollapsed ? 34 : 48;
            var gripStub = CompactCollapsed ? 4 : 5;
            Grip.Width = flat ? gripLong : gripStub;
            Grip.Height = flat ? gripStub : gripLong;

            
            TitleRow.Visibility = flat || CompactBody ? Visibility.Collapsed : Visibility.Visible;

            // 横条时整条高度是固定的，让内容自然排开；竖排时留出可滚动的剩余空间。
            BodyRow.Height = flat ? GridLength.Auto : new GridLength(1, GridUnitType.Star);

            ApplyBodyLayout();

            
            ToolStack.ColumnSpacing = flat ? 8 : ToolGap;
            ToolStack.RowSpacing = flat ? 8 : ToolGap;
            ToolStack.HorizontalAlignment = flat ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;

            Sep.Margin = flat ? new Thickness(10, 4, 10, 4) : new Thickness(2, 3, 2, 3);

            
            
            var footerGap = flat ? FooterFlatSpacingDip : 2;
            FooterStack.ColumnSpacing = footerGap;
            FooterStack.RowSpacing = footerGap;
            FooterStack.HorizontalAlignment = flat ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;

            
            
            
            
            
            var hiddenFooter = App.Settings.Current.SidebarFooterHidden ?? Array.Empty<string>();
            foreach (var (key, btn) in FooterItems())
                btn.Visibility = hiddenFooter.Contains(key) ? Visibility.Collapsed : Visibility.Visible;

            var footerCount = VisibleFooterCount();
            FooterStack.Visibility = footerCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            Sep.Visibility = footerCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            
            LayFooter(flat);

            
            foreach (var b in _toolButtons)
            {
                b.MinWidth = flat ? (CompactBody ? 56 : 64) : 0;
                b.MinHeight = flat ? (CompactBody ? 42 : 48) : ToolButtonH;
                b.Padding = flat
                    ? new Thickness(4, 6, 4, 6)
                    : new Thickness(0, CompactBody ? 4 : 8, 0, CompactBody ? 4 : 8);
            }
            foreach (var (_, b) in FooterItems())
            {
                b.MinWidth = flat ? (CompactBody ? 88 : FooterFlatButtonWidthDip) : 0;
                
                b.MinHeight = flat ? (CompactBody ? 28 : 32) : FooterButtonH;
                b.Padding = flat ? new Thickness(6, 2, 6, 2) : new Thickness(8, 4, 8, 4);
                b.HorizontalContentAlignment = flat ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            }

            ApplyFooterContent(flat);

            
            ToolsScroll.VerticalScrollMode = flat ? ScrollMode.Disabled : ScrollMode.Auto;
            ToolsScroll.VerticalScrollBarVisibility = flat ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            ToolsScroll.HorizontalScrollMode = flat ? ScrollMode.Auto : ScrollMode.Disabled;
            ToolsScroll.HorizontalScrollBarVisibility = flat ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            ApplyScrollLimit();
            if (_foldIcon is not null)
            {
                
                var dir = edge;
                _foldIcon.Glyph = dir switch
                {
                    "left" => "\uE76C",      
                    "top" => "\uE70D",       
                    "bottom" => "\uE70E",    
                    _ => "\uE76B",           
                };
            }
        }
        catch (Exception ex)
        {
            Log("排版失败: " + ex.Message);
        }
    }

    private void LayFooter(bool flat)
    {
        FooterStack.RowDefinitions.Clear();
        FooterStack.ColumnDefinitions.Clear();
        FooterStack.Children.Clear();

        var visible = FooterItems().Where(x => x.Btn.Visibility == Visibility.Visible).ToArray();
        var n = visible.Length;
        if (n == 0) return;

        
        var cols = flat ? n : Math.Max(1, Math.Min(Columns, n));
        var rows = (int)Math.Ceiling(n / (double)cols);

        for (var c = 0; c < cols; c++)
            FooterStack.ColumnDefinitions.Add(new ColumnDefinition
            {
                
                Width = flat ? GridLength.Auto : new GridLength(1, GridUnitType.Star),
            });
        for (var r = 0; r < rows; r++)
            FooterStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var i = 0;
        foreach (var (_, btn) in FooterItems())
        {
            if (btn.Visibility != Visibility.Visible) continue;      
            Grid.SetRow(btn, i / cols);
            Grid.SetColumn(btn, i % cols);
            FooterStack.Children.Add(btn);
            i++;
        }
    }

    private void ApplyFooterContent(bool flat)
    {
        SetFooterButton(FoldButton, "\uE76C", "收起", flat, out _foldIcon);
        SetFooterButton(PinButton, "\uE718", "常驻", flat, out _pinIcon);
        SetFooterButton(ResetButton, "\uE777", "位置复原", flat, out _);
        
        
        
        
        SetFooterButton(HideButton, "\uE89F", "隐藏", flat, out _);
        SetFooterImageButton(OpenAppButton, "打开应用", flat);
        UpdatePinVisual();
    }

    private void SetFooterImageButton(Button b, string label, bool flat)
    {
        var text = new TextBlock
        {
            Text = label,
            FontSize = flat ? 11 : (CompactBody ? 9.5 : 10.5),
            VerticalAlignment = VerticalAlignment.Center
        };
        var img = new Image
        {
            Source = AppIconImage(),
            Width = flat ? 14 : (CompactBody ? 14 : 17),
            Height = flat ? 14 : (CompactBody ? 14 : 17),
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        if (flat)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            row.Children.Add(img);
            row.Children.Add(text);
            b.Content = row;
        }
        else
        {
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(img);
            col.Children.Add(text);
            b.Content = col;
        }
    }

    private void SetFooterButton(Button b, string glyph, string label, bool flat, out FontIcon icon)
    {
        var text = new TextBlock
        {
            Text = label,
            FontSize = flat ? 11 : (CompactBody ? 9.5 : 10.5),
            VerticalAlignment = VerticalAlignment.Center
        };
        icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = flat ? 13 : (CompactBody ? 13 : 15),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        if (flat)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            row.Children.Add(icon);
            row.Children.Add(text);
            b.Content = row;
        }
        else
        {
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(icon);
            col.Children.Add(text);
            b.Content = col;
        }
    }

    private (string Key, Button Btn)[] FooterItems() => new (string, Button)[]
    {
        (SidebarFooterKeys.Fold, FoldButton),
        (SidebarFooterKeys.Pin, PinButton),
        (SidebarFooterKeys.Reset, ResetButton),
        (SidebarFooterKeys.Hide, HideButton),
        (SidebarFooterKeys.OpenApp, OpenAppButton),
    };

    private static int VisibleFooterCount()
    {
        var hidden = App.Settings.Current.SidebarFooterHidden ?? Array.Empty<string>();
        return SidebarFooterKeys.All.Count(k => !hidden.Contains(k));
    }

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    /// <summary>窗口自己所在那块屏的工作区（多屏/投影时贴的应是当前屏，不是主屏）。</summary>
    private Windows.Graphics.RectInt32 WorkArea()
    {
        try
        {
            if (_appWindow is not null)
            {
                var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
                if (area is not null) return area.WorkArea;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.Layout.cs:642", __ex); }
        return DisplayArea.Primary.WorkArea;
    }

    private SizeInt32 PlannedSize()
    {
        var scale = Scale();
        if (!_expanded) return CollapsedSize();

        var footerCount = VisibleFooterCount();
        var lim = ExpandedLimits();
        int dipW, dipH;

        if (IsFlat)
        {
            
            
            
            var count = Math.Max(1, _toolButtons.Count);
            var cell = CompactBody ? 56 : 64;
            var toolsRow = count * cell + (count - 1) * 8 + FlatRowPadDip;
            var footerCell = CompactBody ? 88 : FooterFlatButtonWidthDip;
            var footerRow = footerCount > 0
                ? footerCount * footerCell + (footerCount - 1) * FooterFlatSpacingDip + FlatRowPadDip
                : 0;

            dipW = (int)Math.Min(Math.Max(Math.Max(FlatMinLength, toolsRow), footerRow), lim.W);
            dipH = (int)Math.Round(FlatPlannedHeight(dipW, lim.H));
        }
        else
        {
            
            var cols = Columns;
            dipW = (cols > 1 ? cols * CellWidth + (cols - 1) * ToolGap + 12 : BarWidth) + SoftwareBarWidth;
            dipH = ExpandedHeight(dipW, lim.H);
        }

        return new SizeInt32((int)Math.Round(dipW * scale), (int)Math.Round(dipH * scale));
    }

    /// <summary>
    /// 横条模式的高度：工具行 + 快捷应用行 + 分隔线 + 操作按钮行，量出来为准。
    /// 从前是按固定厚度给的，软件栏挪成独立一行后就量不准了（2026-11-22）。
    /// </summary>
    private double FlatPlannedHeight(int dipW, double limitH)
    {
        try
        {
            ExpandedView.Measure(new Windows.Foundation.Size(dipW, double.PositiveInfinity));
            var want = ExpandedView.DesiredSize.Height;
            if (want > 1) return Math.Min(Math.Ceiling(want) + 2, limitH);
        }
        catch (Exception ex)
        {
            Log("量横条高度失败: " + ex.Message);
        }

        var h = 11 + (CompactBody ? 42 : 48);
        if (HasPinnedApps) h += 3 + (CompactBody ? 40 : 44);
        if (VisibleFooterCount() > 0) h += 9 + (CompactBody ? 28 : 32);
        return Math.Min(h, limitH);
    }

    private int ExpandedHeight(int dipW, double limitH)
    {
        
        
        if (!HeightAuto && Columns <= 1) return (int)Math.Round(limitH);

        try
        {
            var want = MeasurePanelHeight(dipW);
            if (want > 1) return (int)Math.Min(Math.Ceiling(want) + 2, limitH);   
        }
        catch (Exception ex)
        {
            Log("量展开面板高度失败: " + ex.Message);
        }

        
        var cols = Math.Max(1, Columns);
        var rows = Math.Max(1, (int)Math.Ceiling(Math.Max(1, _toolButtons.Count) / (double)cols));
        var fn = VisibleFooterCount();
        
        var fcols = Math.Max(1, Math.Min(cols, fn));
        var frows = fn > 0 ? (int)Math.Ceiling(fn / (double)fcols) : 0;
        var above = TopSoftwareBarHeight();
        var body = 34 + above + rows * (ToolButtonH + ToolGap) + (frows > 0 ? 10 + frows * (FooterButtonH + 2) : 0) + 14;
        return (int)Math.Min(body, limitH);
    }

    /// <summary>
    /// 量展开面板的期望高度。软件栏在左时它占满整列、不参与定高，
    /// 量之前先把高度压到 0；否则应用一多面板就跟着长高（2026-11-28）。
    /// </summary>
    private double MeasurePanelHeight(int dipW)
    {
        var pinInColumn = !IsFlat && !(PinnedAbove && HasPinnedApps);
        var cap = SoftwarePane.MaxHeight;
        if (pinInColumn) SoftwarePane.MaxHeight = 0;
        try
        {
            ExpandedView.Measure(new Windows.Foundation.Size(dipW, double.PositiveInfinity));
            return ExpandedView.DesiredSize.Height;
        }
        finally
        {
            if (pinInColumn) SoftwarePane.MaxHeight = cap;
        }
    }

    private (double W, double H) ExpandedLimits()
    {
        var scale = Scale();
        var work = WorkArea();
        var workW = work.Width / scale - 32;          
        var workH = work.Height / scale - 32;

        if (IsFlat)
        {
            // 长度仍是整屏的九成；高度不再写死，按内容量（工具 + 快捷应用 + 操作按钮）。
            var wantLen = Math.Max(FlatMinLength, workW * 0.92);
            return (Math.Min(workW, wantLen), Math.Min(workH, FlatMaxThicknessDip));
        }

        
        
        
        var cols = Columns;
        var wantW = (cols > 1 ? cols * CellWidth + (cols - 1) * ToolGap + 12 : BarWidth) + SoftwareBarWidth;
        var maxH = cols > 1 ? workH : workH * SingleColumnMaxHeightRatio;
        return (Math.Min(workW, wantW), maxH);
    }

    private void ApplyScrollLimit()
    {
        try
        {
            if (!_expanded) return;
            var scale = Scale();
            var work = WorkArea();

            if (IsFlat)
            {
                var chrome = 12 + 24;                                    
                ToolsScroll.MaxWidth = Math.Max(120, work.Width / scale - 32 - chrome);
                ToolsScroll.MaxHeight = double.PositiveInfinity;
                ToolsScroll.MinHeight = 0;                               
            }
            else
            {
                var title = TitleRow.Visibility == Visibility.Visible ? 26 : 0;
                
                
                var fn = VisibleFooterCount();
                var fcols = Math.Max(1, Math.Min(Columns, fn));
                var frows = fn > 0 ? (int)Math.Ceiling(fn / (double)fcols) : 0;
                var footer = frows > 0 ? frows * FooterButtonH + (frows - 1) * 2 : 0;

                // 快捷应用摆在工具上方时，上面那条要单独留出高度（按实际行数，最多三行）。
                var above = TopSoftwareBarHeight();

                var chrome = title + 7 + footer + 17 + 9 + above;
                var max = Math.Max(120, ExpandedLimits().H - chrome);
                ToolsScroll.MaxHeight = max;
                
                
                
                ToolsScroll.MinHeight = !HeightAuto && Columns <= 1 ? max : 0;
                ToolsScroll.MaxWidth = double.PositiveInfinity;
            }
        }
        catch (Exception ex)
        {
            Log("算滚动范围失败: " + ex.Message);
        }
    }

    private void ApplySize()
    {
        if (_appWindow is null) return;
        try
        {
            ApplyScrollLimit();
            var size = PlannedSize();
            _appWindow.Resize(size);
            ApplyRoundRegion(size);                        
        }
        catch (Exception ex)
        {
            Log("改尺寸失败: " + ex.Message);
        }
    }

    private void ApplyRoundRegion(SizeInt32 size)
    {
        if (_appWindow is null) return;
        try
        {
            var radius = (int)Math.Round(8 * Scale());
            // 展开态走系统原生圆角，收起态用圆角区域裁剪（透明角落不拦指针）。
            Services.Overlay.OverlayWindowHost.ApplyWindowShape(this, size.Width, size.Height, radius,
                preferNativeRounded: _expanded);
        }
        catch (Exception ex)
        {
            Log("圆角区域失败: " + ex.Message);
        }
    }

    private void RefreshWindowShape()
    {
        try { ApplyRoundRegion(_expanded ? PlannedSize() : CollapsedSize()); }
        catch (Exception ex) { Log("刷新窗口形状失败: " + ex.Message); }
    }

    private SizeInt32 CollapsedSize()
    {
        var scale = Scale();
        var thick = CompactCollapsed ? CollapsedCompactThicknessDip : CollapsedThicknessDip;
        var len = CompactCollapsed ? CollapsedCompactLengthDip : CollapsedLengthDip;
        var dipW = IsFlat ? len : thick;
        var dipH = IsFlat ? thick : len;
        return new SizeInt32((int)Math.Round(dipW * scale), (int)Math.Round(dipH * scale));
    }

    private PointInt32 EdgePosition(int width, int height)
    {
        var work = WorkArea();

        var edge = Edge;
        var flat = edge is "top" or "bottom";

        var alongLen = flat ? work.Width : work.Height;
        var myLen = flat ? width : height;
        var free = Math.Max(0, alongLen - myLen);

        
        
        
        var offset = _liveRatio < 0 ? free / 2.0 : Math.Clamp(_liveRatio * free, 0, free);

        
        
        
        var gap = _expanded ? 0 : (int)Math.Round(CollapsedGapDip * Scale());

        return edge switch
        {
            "left" => new PointInt32(work.X + gap, (int)Math.Round(work.Y + offset)),
            "top" => new PointInt32((int)Math.Round(work.X + offset), work.Y + gap),
            "bottom" => new PointInt32((int)Math.Round(work.X + offset), work.Y + work.Height - height - gap),
            _ => new PointInt32(work.X + work.Width - width - gap, (int)Math.Round(work.Y + offset))
        };
    }

    private PointInt32 OutwardOffset(PointInt32 p, int dist)
    {
        if (dist < 1) dist = 1;

        return Edge switch
        {
            "left" => new PointInt32(p.X - dist, p.Y),
            "top" => new PointInt32(p.X, p.Y - dist),
            "bottom" => new PointInt32(p.X, p.Y + dist),
            _ => new PointInt32(p.X + dist, p.Y)
        };
    }

    private void MoveToEdge(bool verify = true)
    {
        if (_appWindow is null) return;
        try
        {
            
            var size = PlannedSize();
            var pos = EdgePosition(size.Width, size.Height);
            var x = pos.X;
            var y = pos.Y;

            if (!verify)
            {
                _appWindow.Move(pos);
                return;
            }

            
            var target = new PointInt32(x, y);
            for (var i = 0; i < 4; i++)
            {
                _appWindow.Move(target);
                var now = _appWindow.Position;
                var dx = x - now.X;
                var dy = y - now.Y;
                if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2) break;
                target = new PointInt32(target.X + dx, target.Y + dy);
            }
        }
        catch (Exception ex)
        {
            Log("贴边失败: " + ex.Message);
        }
    }
}
