using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>本机运行过的版本记录弹窗。只展示，底部只有「关闭」。</summary>
public sealed partial class VersionHistoryDialog : ContentDialog
{
    public VersionHistoryDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ListScroll.MaxHeight = Math.Clamp(available - 260, 240, 430);
        };

        var records = VersionHistory.Load();
        if (records.Count == 0)
        {
            ListPanel.Children.Add(new TextBlock
            {
                Text = "本机还没有版本记录（这次启动就会记下第一条）。",
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        var current = ShellConfig.ShellVersion;
        foreach (var record in records)
        {
            var isCurrent = string.Equals(record.Version, current, StringComparison.OrdinalIgnoreCase);
            var channel = record.Channel.Length > 0 ? $"  [{record.Channel}]" : "";

            var row = new StackPanel { Spacing = 2, Padding = new Thickness(0, 4, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = VersionHistory.Display(record) + channel + (isCurrent ? "  ·  当前版本" : ""),
                TextWrapping = TextWrapping.Wrap,
            });
            row.Children.Add(new TextBlock
            {
                Text = $"首次运行 {record.FirstSeen:yyyy-MM-dd HH:mm} · 最近一次 {record.LastSeen:yyyy-MM-dd HH:mm}",
                FontSize = 12,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
            });
            ListPanel.Children.Add(row);
        }
    }
}
