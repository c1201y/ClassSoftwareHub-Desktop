using System;
using System.Linq;
using ClassSoftwareHub.Desktop.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>抽号记录弹窗：按轮展示时间、重复/不重复、抽取内容与轮次分界；底部只有「关闭」。</summary>
public sealed partial class PickNumberHistoryDialog : ContentDialog
{
    private readonly Action _onReset;

    public PickNumberHistoryDialog(Action onReset)
    {
        InitializeComponent();
        _onReset = onReset;
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ListScroll.MaxHeight = Math.Clamp(available - 260, 240, 460);
        };

        Render();
    }

    private void Render()
    {
        ListPanel.Children.Clear();
        var history = PickNumberHistory.Load();

        if (history.Rounds.Count == 0 || history.Rounds.All(r => r.Draws.Count == 0))
        {
            ListPanel.Children.Add(new TextBlock
            {
                Text = "还没有抽号记录。抽一次号就会记下时间与结果。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Services.ThemeBrush.Get(this, "TextFillColorSecondaryBrush"),
            });
            return;
        }

        var secondary = Services.ThemeBrush.Get(this, "TextFillColorSecondaryBrush");
        foreach (var round in history.Rounds.AsEnumerable().Reverse())
        {
            var card = new Border
            {
                Style = (Style)App.Current.Resources["CshCardStyle"],
                Padding = new Thickness(14, 10, 14, 10),
            };
            var body = new StackPanel { Spacing = 6 };

            var title = $"第 {round.Number} 轮 · {(round.NoRepeat ? "不重复" : "可重复")}";
            var range = round.StartedAt.ToString("yyyy-MM-dd HH:mm:ss")
                        + (round.EndedAt.HasValue ? $" ~ {round.EndedAt.Value:HH:mm:ss}" : " ~ 进行中");
            if (!string.IsNullOrWhiteSpace(round.Reason)) title += $"  ·  {round.Reason}";

            body.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            body.Children.Add(new TextBlock
            {
                Text = $"{range} · 共 {round.Draws.Count} 次",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = secondary,
            });

            foreach (var draw in round.Draws.AsEnumerable().Reverse())
            {
                body.Children.Add(new TextBlock
                {
                    Text = $"{draw.At:HH:mm:ss}  {draw.Values}"
                           + (string.IsNullOrWhiteSpace(draw.Pool) ? "" : $"   [{draw.Pool}]"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                });
            }

            card.Child = body;
            ListPanel.Children.Add(card);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _onReset();
        Render();
    }
}
