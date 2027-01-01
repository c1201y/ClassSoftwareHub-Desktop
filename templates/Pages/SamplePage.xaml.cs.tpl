using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Desktop.Pages;

public sealed partial class SamplePage : Page
{
    public SamplePage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        IncludeEmpty.Toggled -= SaveChoice;
        IncludeEmpty.IsOn = App.Settings.Current.SampleIncludeEmpty;
        IncludeEmpty.Toggled += SaveChoice;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => IncludeEmpty.Toggled -= SaveChoice;

    private void SaveChoice(object sender, RoutedEventArgs e)
    {
        App.Settings.Current.SampleIncludeEmpty = IncludeEmpty.IsOn;
        App.Settings.Save();
    }
}
