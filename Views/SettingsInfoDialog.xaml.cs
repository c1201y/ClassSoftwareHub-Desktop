using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>设置项旁的 ⓘ 说明弹窗。只展示说明，底部只有「关闭」。</summary>
public sealed partial class SettingsInfoDialog : ContentDialog
{
    public SettingsInfoDialog(string title, params string[] paragraphs)
    {
        InitializeComponent();
        Title = title;
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        foreach (var text in paragraphs)
        {
            InfoPanel.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            InfoScroll.MaxHeight = System.Math.Clamp(available - 260, 180, 460);
        };
    }
}
