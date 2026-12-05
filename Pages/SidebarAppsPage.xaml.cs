using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using ClassSoftwareHub.Desktop.Views.Picker;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 应用扩展：快捷应用与它们的全局组合键（2026-11-28 从侧边布局页拆出）。
/// 列表用 SettingsCard 一行一个应用，和其余设置页同一套观感。
/// </summary>
public sealed partial class SidebarAppsPage : Page
{
    private readonly List<string> _ids = new();


    public SidebarAppsPage()
    {
        InitializeComponent();

        Core.WheelRelay.Attach(this, PageScroll);

        Loaded += (_, _) =>
        {
            LoadModuleIds();
            RefreshPinnedSettings();
        };

        ActualThemeChanged += (_, _) => RefreshPinnedSettings();

    }

    /// <summary>「快捷应用」模块是否已经在侧边栏里，决定添加后要不要顺手加进去。</summary>
    private void LoadModuleIds()
    {
        _ids.Clear();
        foreach (var id in App.Settings.Current.SidebarModuleIds ?? Array.Empty<string>())
        {
            if (!_ids.Contains(id)) _ids.Add(id);
        }
    }

    private void Save()
    {
        App.Settings.Current.SidebarModuleIds = _ids.ToArray();
        App.Settings.Save();
        ToolSidebarWindow.ApplyModules();
    }

    private void Refresh() => RefreshPinnedSettings();

    private static TextBlock EmptyHint(string text) => new()
    {
        Text = text,
        Margin = new Thickness(0, 4, 0, 0),
        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    /// <summary>一屏两栏：上面是应用本身，下面是为它录的全局组合键，逐行对齐。</summary>
    private void RefreshPinnedSettings()
    {
        PinnedAppsPanel.Children.Clear();

        PinnedAppLauncher.EnsureIds();
        var apps = App.Settings.Current.PinnedApps ?? new List<PinnedApp>();

        if (apps.Count == 0)
        {
            PinnedAppsPanel.Children.Add(EmptyHint("还没有快捷应用。"));
            PinnedStatusText.Text = "";
            return;
        }

        foreach (var app in apps)
        {
            var name = PinnedAppLauncher.DisplayName(app);

            var edit = new Button { Content = "编辑", Tag = app.Id, MinWidth = 0 };
            edit.Click += EditPinned_Click;
            var remove = new Button { Content = "移除", Tag = app.Id, MinWidth = 0 };
            remove.Click += RemovePinned_Click;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actions.Children.Add(edit);
            actions.Children.Add(remove);

            // 用真实图标而不是通用字形：快捷应用列表里一眼就能认出来是哪一支（2026-11-28）。
            var icon = AppIconService.Get(app.Path);
            var card = new SettingsCard
            {
                Header = name,
                Content = actions,
                HeaderIcon = icon is null
                    ? new FontIcon { Glyph = "\uE71D" }
                    : new ImageIcon { Source = icon, Width = 20, Height = 20 },
            };
            if (!string.IsNullOrWhiteSpace(app.Arguments)) card.Description = app.Arguments;
            ToolTipService.SetToolTip(card, app.Path);
            PinnedAppsPanel.Children.Add(card);

        }

    }


    private async void AddPinnedApp_Click(object sender, RoutedEventArgs e) => await ShowAppPickerAsync();

    private async void AddPinnedShortcut_Click(object sender, RoutedEventArgs e) => await PickAndAddAsync(".lnk", "选择快捷方式");

    private async void AddPinnedFile_Click(object sender, RoutedEventArgs e) => await PickAndAddAsync("*", "选择文件");

    private async Task PickAndAddAsync(string filter, string title)
    {
        try
        {
            var path = await PickFileAsync(filter, title);
            if (path is null) return;

            if (!AddPinnedPath(path, null))
            {
                PinnedStatusText.Text = "这个程序已经在快捷应用里了。";
                return;
            }

            AfterPinnedChanged();
            PinnedStatusText.Text = "已添加：" + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            PinnedStatusText.Text = "添加失败：" + ex.Message;
        }
    }

    private async Task<string?> PickFileAsync(string filter, string title)
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
            CommitButtonText = title,
        };
        picker.FileTypeFilter.Add(filter);
        Core.WindowHandle.BindPicker(picker, this);

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private bool AddPinnedPath(string path, string? name)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        var apps = App.Settings.Current.PinnedApps;
        if (apps.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase))) return false;

        apps.Add(new PinnedApp
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name!,
            Path = path,
        });
        return true;
    }

    private void AfterPinnedChanged()
    {
        App.Settings.Save();

        if (!_ids.Contains("pinned-apps"))
        {
            _ids.Insert(0, "pinned-apps");
            Save();
        }
        else
        {
            ToolSidebarWindow.ApplyModules();
        }

        App.MainWindow?.RefreshHotkeys();
        Refresh();
    }

    private async Task ShowAppPickerAsync()
    {
        List<ScannedApp> scanned;
        try
        {
            PinnedStatusText.Text = "正在扫描本机应用…";
            scanned = await Task.Run(InstalledAppScanner.Scan);
        }
        catch (Exception ex)
        {
            PinnedStatusText.Text = "扫描失败：" + ex.Message;
            return;
        }

        var existingPaths = (App.Settings.Current.PinnedApps ?? new List<PinnedApp>())
            .Select(a => a.Path)
            .ToList();

        var dialog = new AppPickerDialog(scanned, existingPaths) { XamlRoot = XamlRoot };
        var result = await dialog.ShowAsync();

        if (result == ContentDialogResult.Secondary)
        {
            var path = await PickFileAsync("*", "选择应用");
            if (path is null) return;

            if (!AddPinnedPath(path, null))
            {
                PinnedStatusText.Text = "这个程序已经在快捷应用里了。";
                return;
            }

            AfterPinnedChanged();
            PinnedStatusText.Text = "已添加：" + Path.GetFileName(path);
            return;
        }

        if (result != ContentDialogResult.Primary) return;

        // 勾选集就是"最终的侧边栏快捷应用"：没勾的从列表里去掉，新勾的加进来。
        var chosen = dialog.Selected;
        var chosenPaths = new HashSet<string>(chosen.Select(c => c.Path), StringComparer.OrdinalIgnoreCase);

        var removed = 0;
        foreach (var app in (App.Settings.Current.PinnedApps ?? new List<PinnedApp>()).ToList())
        {
            if (chosenPaths.Contains(app.Path)) continue;
            if (PinnedAppLauncher.RemoveById(app.Id)) removed++;
        }

        var added = chosen.Count(a => AddPinnedPath(a.Path, a.Name));

        if (added == 0 && removed == 0)
        {
            PinnedStatusText.Text = "没有变化。";
            return;
        }

        AfterPinnedChanged();
        PinnedStatusText.Text = (added, removed) switch
        {
            (> 0, > 0) => $"已添加 {added} 个、移除 {removed} 个。",
            (> 0, 0) => added == 1 ? "已添加 1 个应用。" : $"已添加 {added} 个应用。",
            _ => $"已移除 {removed} 个。",
        };
    }

    private async void EditPinned_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id) return;
        var app = App.Settings.Current.PinnedApps.FirstOrDefault(a => a.Id == id);
        if (app is null) return;

        var nameBox = new TextBox
        {
            Text = PinnedAppLauncher.DisplayName(app),
            Header = "显示名称",
            MaxLength = 60,
        };
        var argsBox = new TextBox
        {
            Text = app.Arguments ?? "",
            Header = "启动参数（可选）",
            PlaceholderText = "例如 /min 或 --profile work",
            MaxLength = 400,
        };
        var pathText = new TextBlock
        {
            Text = app.Path,
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(nameBox);
        content.Children.Add(argsBox);
        content.Children.Add(pathText);

        var dialog = new ContentDialog
        {
            RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = XamlRoot,
            Title = "编辑快捷应用",
            Content = content,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        }
        catch (Exception ex)
        {
            PinnedStatusText.Text = "打开编辑窗口失败：" + ex.Message;
            return;
        }

        var name = nameBox.Text.Trim();
        app.Name = string.IsNullOrWhiteSpace(name)
            ? Path.GetFileNameWithoutExtension(app.Path)
            : name;
        app.Arguments = argsBox.Text.Trim();
        App.Settings.Save();
        ToolSidebarWindow.ApplyModules();
        RefreshPinnedSettings();
        PinnedStatusText.Text = "已保存：" + PinnedAppLauncher.DisplayName(app);
    }


    private void RemovePinned_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id) return;
        if (!PinnedAppLauncher.RemoveById(id)) return;

        App.MainWindow?.RefreshHotkeys();
        ToolSidebarWindow.ApplyModules();
        Refresh();
        PinnedStatusText.Text = "已移除。";
    }







}
