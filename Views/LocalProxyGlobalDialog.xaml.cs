using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>启用全局加速前的确认弹窗（2026-12-26）。</summary>
public sealed partial class LocalProxyGlobalDialog : ContentDialog
{
    public LocalProxyGlobalDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogButtonStyle"];
        PrimaryButtonStyle = (Style)Resources["DialogButtonStyle"];
    }
}
