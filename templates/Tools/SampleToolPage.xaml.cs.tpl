using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

public sealed partial class SampleToolPage : Page
{
    private readonly SampleService _service = new();

    public SampleToolPage() => InitializeComponent();

    private void Count_Click(object sender, RoutedEventArgs e)
    {
        var count = _service.CountLines(Input.Text, App.Settings.Current.SampleIncludeEmpty, default);
        Result.Text = $"{count} 行";
    }
}
