using System;
using System.Collections.Generic;
using System.Linq;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 侧边栏的位置、尺寸、显示、动效与底部按钮（2026-11-28 从侧边布局页拆出）。
/// 这一页只改 AppSettings 再让侧边栏按新值重排，不碰侧边栏窗口本身。
/// </summary>
public sealed partial class SidebarLookPage : Page
{
    private const double DipScale = 0.972;

    private bool _toolSync = true;
    private double _dropDip = DipScale;
    private bool _edgeRebuild;
    private bool _footerSync;
    private DispatcherQueueTimer? _heightSaveTimer;

    public SidebarLookPage()
    {
        InitializeComponent();

        Core.WheelRelay.Attach(this, PageScroll);

        Loaded += (_, _) =>
        {
            InitToolSettings();
            SyncSettings();
        };

        Unloaded += (_, _) =>
        {
            _heightSaveTimer?.Stop();
            _heightSaveTimer = null;
        };
    }

    /// <summary>把存档里的值填回控件；填的过程中压住各控件的事件，避免回写。</summary>
    private void SyncSettings()
    {
        var s = App.Settings.Current;

        _toolSync = true;
        try
        {
            SidebarSwitch.IsOn = s.SidebarEnabled;
            LongLabelSwitch.IsOn = s.SidebarLongLabels;
            PaletteTopSwitch.IsOn = s.PaletteOnTop;
            HeightAutoSwitch.IsOn = s.SidebarHeightAuto;

            GuardModeCombo.SelectedIndex = TopmostGuardModes.Normalize(s.TopmostGuardMode) switch
            {
                TopmostGuardModes.ZOrder => 1,
                TopmostGuardModes.Foreground => 2,
                TopmostGuardModes.Timer => 3,
                _ => 0,
            };

            SidebarModeCombo.SelectedIndex = s.SidebarMode == "free" ? 1 : 0;
            SidebarDensityCombo.SelectedIndex = s.SidebarDensity == "compact" ? 1 : 0;
            SidebarExpandedDensityCombo.SelectedIndex = s.SidebarExpandedDensity switch
            {
                "standard" => 1,
                "compact" => 2,
                _ => 0,
            };
            SidebarColumnsCombo.SelectedIndex = s.SidebarColumns == 3 ? 0 : 1;
            SidebarPinnedPositionCombo.SelectedIndex =
                string.Equals(s.SidebarPinnedPosition, "top", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            SidebarGapCombo.SelectedIndex = GapIndex(s.SidebarCollapsedGap);
            DropAnimCombo.SelectedIndex = DropDipScale(s.SidebarDropAnim) < 0.999 ? 1 : 0;

            var raw = s.SidebarHeightRatio;
            if (double.IsNaN(raw) || raw <= 0) raw = ToolSidebarWindow.DefaultHeightRatio;
            var percent = Math.Clamp((int)Math.Round(raw * 100), 45, 95);
            HeightRatioSlider.Value = percent;
            HeightRatioText.Text = percent + "%";
        }
        finally
        {
            _toolSync = false;
        }

        SyncFooterToggles();
    }

    /// <summary>底部五颗按钮的显示状态（存档里记的是「被隐藏的」）。</summary>
    private void SyncFooterToggles()
    {
        var hidden = App.Settings.Current.SidebarFooterHidden ?? Array.Empty<string>();

        _footerSync = true;
        try
        {
            FoldToggle.IsOn = !hidden.Contains(SidebarFooterKeys.Fold);
            PinToggle.IsOn = !hidden.Contains(SidebarFooterKeys.Pin);
            ResetToggle.IsOn = !hidden.Contains(SidebarFooterKeys.Reset);
            HideToggle.IsOn = !hidden.Contains(SidebarFooterKeys.Hide);
            OpenAppToggle.IsOn = !hidden.Contains(SidebarFooterKeys.OpenApp);
        }
        finally
        {
            _footerSync = false;
        }
    }

    private void InitToolSettings()
    {
        var s = App.Settings.Current;

        
        
        if (s.SidebarEdge is not ("left" or "both" or "right"))
        {
            s.SidebarEdge = "right";
            App.Settings.Save();
        }

        
        if (s.SidebarFreeEdge is not ("left" or "right" or "top" or "bottom"))
        {
            s.SidebarFreeEdge = "right";
            App.Settings.Save();
        }

        RebuildEdgeCombo();
        UpdateSidebarHints();
    }

    private void RebuildEdgeCombo()
    {
        var s = App.Settings.Current;
        var free = s.SidebarMode == "free";

        _edgeRebuild = true;
        try
        {
            SidebarEdgeCombo.Items.Clear();
            if (free)
            {
                AddEdgeItem("左边", "left");
                AddEdgeItem("右边", "right");
                AddEdgeItem("上边", "top");
                AddEdgeItem("下边", "bottom");
                SelectEdge(s.SidebarFreeEdge);
            }
            else
            {
                AddEdgeItem("左边", "left");
                AddEdgeItem("左右两边", "both");
                AddEdgeItem("右边", "right");
                SelectEdge(s.SidebarEdge);
            }
        }
        finally
        {
            _edgeRebuild = false;
        }
    }

    private void AddEdgeItem(string text, string tag) =>
        SidebarEdgeCombo.Items.Add(new ComboBoxItem { Content = text, Tag = tag });

    private void SelectEdge(string tag)
    {
        foreach (var item in SidebarEdgeCombo.Items)
        {
            if (item is ComboBoxItem it && it.Tag as string == tag)
            {
                SidebarEdgeCombo.SelectedItem = it;
                return;
            }
        }
        if (SidebarEdgeCombo.Items.Count > 0) SidebarEdgeCombo.SelectedIndex = 0;
    }

    private void UpdateSidebarHints()
    {
        var free = App.Settings.Current.SidebarMode == "free";

        ModeHint.Text = free
            ? "侧边栏可吸附屏幕任意一条边；贴上边或下边时呈横条。"
            : "侧边栏只吸附屏幕左右两条边，可选左右同时显示。";

        EdgeHint.Text = free
            ? "四条边均可吸附；贴上边或下边时侧边栏为横条。拖动收起状态的抓手也可改边。"
            : "选「左右两边」时两侧同时显示，上下位置保持一致，拖动其中一条另一条同步移动。拖动收起状态的抓手也可改边。";
    }

    private void SidebarMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarModeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string mode) return;

        App.Settings.Current.SidebarMode = mode;
        App.Settings.Save();

        
        RebuildEdgeCombo();
        UpdateSidebarHints();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarEdge_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync || _edgeRebuild) return;
        if (SidebarEdgeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string edge) return;

        var s = App.Settings.Current;
        if (s.SidebarMode == "free") s.SidebarFreeEdge = edge;
        else s.SidebarEdge = edge;
        App.Settings.Save();

        if (s.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarDensity_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarDensityCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string style) return;

        App.Settings.Current.SidebarDensity = style;
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarExpandedDensity_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarExpandedDensityCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string style) return;

        App.Settings.Current.SidebarExpandedDensity = style;
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarColumns_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarColumnsCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;

        App.Settings.Current.SidebarColumns = tag == "3" ? 3 : 1;
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarPinnedPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarPinnedPositionCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;

        App.Settings.Current.SidebarPinnedPosition = tag == "top" ? "top" : "left";
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplySetting();
    }

    private void SidebarGap_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (SidebarGapCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;

        App.Settings.Current.SidebarCollapsedGap = int.TryParse(tag, out var v) ? v : 6;
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplyCollapsedGap();
    }

    private static int GapIndex(int gap) => gap switch
    {
        0 => 0,
        2 => 1,
        4 => 2,
        6 => 3,
        10 => 4,
        16 => 5,
        _ => 3,
    };

    private void HeightRatio_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_toolSync) return;

        
        
        var percent = Math.Clamp(
            (int)Math.Round(e.NewValue / 5.0, MidpointRounding.AwayFromZero) * 5, 45, 95);

        App.Settings.Current.SidebarHeightRatio = percent / 100.0;
        if (HeightRatioText is not null) HeightRatioText.Text = percent + "%";

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplyHeightRatio();

        _heightSaveTimer ??= DispatcherQueue.CreateTimer();
        _heightSaveTimer.Interval = TimeSpan.FromMilliseconds(350);
        _heightSaveTimer.IsRepeating = false;
        _heightSaveTimer.Tick -= HeightSaveTimer_Tick;
        _heightSaveTimer.Tick += HeightSaveTimer_Tick;
        _heightSaveTimer.Start();
    }

    private void HeightSaveTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        try { App.Settings.Save(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLookPage", "Pages/SidebarLookPage.xaml.cs:318", __ex); }
    }

    private void HeightAuto_Toggled(object sender, RoutedEventArgs e)
    {
        if (_toolSync) return;

        App.Settings.Current.SidebarHeightAuto = HeightAutoSwitch.IsOn;
        App.Settings.Save();

        if (App.Settings.Current.SidebarEnabled) ToolSidebarWindow.ApplyHeightRatio();
    }

    private static double DropDipScale(string? style) => style == "plain" ? 1.0 : DipScale;

    private void DropAnim_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (DropAnimCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string style) return;

        App.Settings.Current.SidebarDropAnim = style;
        App.Settings.Save();

        _dropDip = DropDipScale(style);
    }

    private void FooterItem_Toggled(object sender, RoutedEventArgs e)
    {
        if (_footerSync) return;                                     
        if (sender is not ToggleSwitch t || t.Tag is not string key) return;

        var hidden = (App.Settings.Current.SidebarFooterHidden ?? Array.Empty<string>()).ToList();
        if (t.IsOn) hidden.Remove(key);
        else if (!hidden.Contains(key)) hidden.Add(key);

        App.Settings.Current.SidebarFooterHidden = hidden.ToArray();
        App.Settings.Save();
        ToolSidebarWindow.ApplyFooterSetting();
    }

    private void PaletteTopSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_toolSync) return;
        App.MainWindow?.SetPaletteOnTop(PaletteTopSwitch.IsOn);
    }

    /// <summary>
    /// 侧边栏置顶守卫的档位（2026-12-06）。四档存在设置里，切换后立即生效，不用重启。
    /// 只管侧边栏：主窗口的「窗口始终置于最前」走 presenter，不经这里。
    /// </summary>
    private void GuardModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (GuardModeCombo.SelectedItem is not ComboBoxItem { Tag: string mode }) return;

        App.Settings.Current.TopmostGuardMode = TopmostGuardModes.Normalize(mode);
        App.Settings.Save();
        TopmostGuard.Apply(App.Settings.Current.TopmostGuardMode);
    }

    private void LongLabelSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_toolSync) return;

        App.Settings.Current.SidebarLongLabels = LongLabelSwitch.IsOn;
        App.Settings.Save();
        ToolSidebarWindow.ApplyModules();
    }

    private void SidebarSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_toolSync) return;
        App.Settings.Current.SidebarEnabled = SidebarSwitch.IsOn;
        App.Settings.Save();
        ToolSidebarWindow.ApplySetting();
    }
}
