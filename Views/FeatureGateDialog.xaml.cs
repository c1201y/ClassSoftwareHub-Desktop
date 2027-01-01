using System;
using System.Collections.Generic;
using ClassSoftwareHub.Desktop.Services;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 「Mercury 前瞻功能」弹窗（2026-12-20）：设置页只留一张入口卡片，各项开关集中到这里。
/// 每个开关改动即时写入 <see cref="AppSettings.FeatureSwitches"/>，底部只有「关闭」。
/// </summary>
public sealed partial class FeatureGateDialog : ContentDialog
{
    private readonly List<(string Key, ToggleSwitch Switch)> _switches = new();
    private bool _updating;

    public FeatureGateDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        BuildItems();

        // ⚠️ XamlRoot.Size 是物理像素，除以 RasterizationScale 才是 DIP。
        //    ContentDialog 的标题与底部按钮会占掉一部分高度，减去后才是列表能用的上限。
        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ItemsScroll.MaxHeight = Math.Clamp(available - 285, 240, 430);
        };

        Refresh();
    }

    /// <summary>按 FeatureGateCatalog 逐项生成子开关行；加功能只改清单。</summary>
    private void BuildItems()
    {
        foreach (var def in FeatureGateCatalog.All)
        {
            if (def.Key is FeatureGateKeys.SidebarV2 or FeatureGateKeys.PluginSystem
                or FeatureGateKeys.EduLink or FeatureGateKeys.AgentWrite) continue;
            var toggle = new ToggleSwitch
            {
                OnContent = "开",
                OffContent = "关",
                MinWidth = 0,
                Tag = def.Key,
            };
            toggle.Toggled += ItemSwitch_Toggled;

            var card = new SettingsCard
            {
                Header = def.Name,
                Description = def.Description,
                HeaderIcon = new FontIcon { Glyph = def.Glyph },
                Content = toggle,
            };

            ItemsPanel.Children.Add(card);
            _switches.Add((def.Key, toggle));
        }
    }

    /// <summary>把总开关与各子开关刷成当前生效值；总开关关闭时子项禁用（原生 Disabled 视觉）。</summary>
    private void Refresh()
    {
        _updating = true;
        try
        {
            var master = FeatureGate.MasterEnabled;
            MasterSwitch.IsOn = master;
            foreach (var (key, toggle) in _switches)
            {
                toggle.IsOn = FeatureGate.IsEnabled(key);
                toggle.IsEnabled = master;
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void MasterSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        FeatureGate.SetEnabled(FeatureGateKeys.Master, MasterSwitch.IsOn);
        ClassSoftwareHub.Desktop.Services.LocalProxy.LocalProxyService.Sync();
        ClassSoftwareHub.Desktop.Services.Overlay.OverlayEntries.SyncAll();
        Refresh();
    }

    private void ItemSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        if (sender is not ToggleSwitch toggle || toggle.Tag is not string key) return;
        FeatureGate.SetEnabled(key, toggle.IsOn);
        ClassSoftwareHub.Desktop.Services.LocalProxy.LocalProxyService.Sync();
        ClassSoftwareHub.Desktop.Services.Overlay.OverlayEntries.SyncAll();
    }
}
