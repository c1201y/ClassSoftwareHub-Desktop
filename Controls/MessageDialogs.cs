using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Controls;

internal static class MessageDialogs
{
    internal static ContentDialog Create(XamlRoot root, string title, string body) => new()
    {
        RequestedTheme = (App.MainWindow?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        XamlRoot = root,
        Title = title,
        Content = new TextBlock { Text = body, FontSize = 13, TextWrapping = TextWrapping.Wrap },
        CloseButtonText = "关闭",
    };
}
