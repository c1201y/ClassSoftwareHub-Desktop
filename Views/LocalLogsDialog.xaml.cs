using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>本地日志弹窗。列表、打开目录与删除确认都在弹窗内完成，底部只有「关闭」。</summary>
public sealed partial class LocalLogsDialog : ContentDialog
{
    private const int PageSize = 10;
    private int _page = 1;
    private LogSessionInfo? _pending;

    public LocalLogsDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ListScroll.MaxHeight = Math.Clamp(available - 270, 240, 430);
        };

        Refresh();
    }

    private void Refresh()
    {
        var items = LogHome.Scan();
        var (bytes, files) = LogHome.Measure();

        DirText.Text = "存放位置：" + LogHome.Root;
        SummaryText.Text = items.Count == 0
            ? "还没有日志目录（应用启动时会自动建立）。"
            : $"共 {items.Count} 次运行 · {FormatSize(bytes)} · {files} 个文件";

        var pageCount = Math.Max(1, (items.Count + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 1, pageCount);
        ListPanel.Children.Clear();

        var from = (_page - 1) * PageSize;
        var to = Math.Min(items.Count, from + PageSize);
        for (var i = from; i < to; i++) ListPanel.Children.Add(BuildRow(items[i]));

        Pager.Visibility = items.Count > PageSize ? Visibility.Visible : Visibility.Collapsed;
        PageText.Text = $"第 {_page} / {pageCount} 页　·　共 {items.Count} 条";
        PrevButton.IsEnabled = _page > 1;
        NextButton.IsEnabled = _page < pageCount;
    }

    private UIElement BuildRow(LogSessionInfo s)
    {
        var title = s.IsLegacy
            ? "升级前的历史日志"
            : $"{s.StartedLocal:yyyy-MM-dd HH:mm:ss} 那次运行";

        var meta = $"{FormatSize(s.Bytes)}　·　{s.FileCount} 个文件"
                   + (s.IsLegacy ? "　·　旧版按模块分的日志，已归档" : "")
                   + (s.IsCurrent ? "　·　当前正在运行" : "");

        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        left.Children.Add(new TextBlock
        {
            Text = meta,
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap,
        });

        var open = new Button { Content = "打开" };
        ToolTipService.SetToolTip(open, "在文件资源管理器中打开这次运行的日志目录。");
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{s.FullPath}\"") { UseShellExecute = true }); }
            catch (Exception ex) { Core.AppLog.Warn("logs", "打开日志目录失败：" + ex.Message); }
        };

        var del = new Button { Content = "删除" };
        if (s.IsCurrent)
        {
            del.IsEnabled = false;
            ToolTipService.SetToolTip(del, "当前正在运行的那份日志，不能删除。");
        }
        else
        {
            ToolTipService.SetToolTip(del, "删掉这次运行留下的全部日志。");
            del.Click += (_, _) => ShowConfirm(s);
        }

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        actions.Children.Add(open);
        actions.Children.Add(del);

        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(left);
        grid.Children.Add(actions);
        return grid;
    }

    private void ShowConfirm(LogSessionInfo s)
    {
        _pending = s;
        var title = s.IsLegacy ? "升级前的历史日志" : $"{s.StartedLocal:yyyy-MM-dd HH:mm:ss} 那次运行";
        ConfirmText.Text = $"删除「{title}」？\n\n{FormatSize(s.Bytes)}、{s.FileCount} 个文件，删除后无法恢复。";
        ListLayer.Visibility = Visibility.Collapsed;
        ConfirmLayer.Visibility = Visibility.Visible;
    }

    private void ConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_pending is not null) LogHome.TryDelete(_pending.Name);
        _pending = null;
        ShowList();
        Refresh();
    }

    private void CancelDelete_Click(object sender, RoutedEventArgs e)
    {
        _pending = null;
        ShowList();
    }

    private void ShowList()
    {
        ConfirmLayer.Visibility = Visibility.Collapsed;
        ListLayer.Visibility = Visibility.Visible;
    }

    private void OpenDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(LogHome.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogHome.Root}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("logs", "打开日志目录失败：" + ex.Message);
        }
    }

    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        _page--;
        Refresh();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        _page++;
        Refresh();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024 * 1024) return $"{bytes / 1024.0 / 1024 / 1024:0.0#} GB";
        if (bytes >= 1024 * 1024) return $"{bytes / 1024.0 / 1024:0.0#} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }
}
