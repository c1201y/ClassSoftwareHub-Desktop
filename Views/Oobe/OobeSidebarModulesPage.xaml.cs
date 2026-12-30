using System;
using System.Collections.Generic;
using System.Linq;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views.Oobe;

/// <summary>
/// 第 6 步：侧边栏模块预览（2026-12-29）。
/// 只做「显示哪些模块」的勾选，不搬完整的侧边布局页；排序由用户进应用自己调。
/// </summary>
public sealed partial class OobeSidebarModulesPage : Page
{
    public OobeSidebarModulesPage()
    {
        InitializeComponent();
        RefreshSummary();
    }

    private OobeDraft? Draft => OobeSession.Current?.Draft;

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var draft = Draft;
        if (draft is null) return;

        var selected = new HashSet<string>(draft.SidebarModuleIds ?? Array.Empty<string>());
        var toggles = new List<(string Id, ToggleSwitch Switch)>();

        var panel = new StackPanel { Spacing = 6 };
        foreach (var module in SidebarModules.All)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = module.Name,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(label, 0);
            row.Children.Add(label);

            var toggle = new ToggleSwitch
            {
                IsOn = selected.Contains(module.Id),
                MinWidth = 0,
                OnContent = "开",
                OffContent = "关",
            };
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);

            panel.Children.Add(row);
            toggles.Add((module.Id, toggle));
        }

        var scroll = new ScrollViewer
        {
            Content = panel,
            MinWidth = 440,
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var dialog = new ContentDialog
        {
            Title = "选择侧边栏模块",
            Content = scroll,
            PrimaryButtonText = "保存",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };

        _ = ShowDialogAsync(dialog, draft, toggles);
    }

    private async System.Threading.Tasks.Task ShowDialogAsync(
        ContentDialog dialog, OobeDraft draft, List<(string Id, ToggleSwitch Switch)> toggles)
    {
        try
        {
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;

            var enabled = new HashSet<string>(
                toggles.Where(t => t.Switch.IsOn).Select(t => t.Id));

            // 保留原有顺序，新加的按模块清单顺序接在后面；排序留给应用内「侧边布局」。
            var list = new List<string>();
            foreach (var id in draft.SidebarModuleIds ?? Array.Empty<string>())
            {
                if (enabled.Contains(id) && SidebarModules.Find(id) is not null && !list.Contains(id))
                {
                    list.Add(id);
                    enabled.Remove(id);
                }
            }
            foreach (var module in SidebarModules.All)
            {
                if (enabled.Remove(module.Id)) list.Add(module.Id);
            }

            draft.SidebarModuleIds = list.ToArray();
            RefreshSummary();
        }
        catch (Exception ex)
        {
            AppLog.Exception("oobe", ex, "侧边栏模块选择弹窗");
        }
    }

    private void RefreshSummary()
    {
        var names = new List<string>();
        foreach (var id in Draft?.SidebarModuleIds ?? Array.Empty<string>())
        {
            if (SidebarModules.Find(id) is { } module && !names.Contains(module.Name))
                names.Add(module.Name);
        }

        SummaryText.Text = names.Count > 0
            ? "当前显示：" + string.Join("、", names)
            : "尚未选择模块，侧边栏暂时没有按钮。";
    }
}
