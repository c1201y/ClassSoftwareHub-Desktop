using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>下载文件夹弹窗。恢复默认即时写入，底部只有「关闭」。</summary>
public sealed partial class DownloadFolderDialog : ContentDialog
{
    public DownloadFolderDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];
        Refresh();
    }

    private void Refresh()
    {
        var custom = App.Settings.Current.DownloadFolder;
        var resolved = Services.DownloadService.SaveDir;

        PathText.Text = string.IsNullOrWhiteSpace(custom)
            ? "系统下载文件夹：" + resolved
            : string.Equals(custom, resolved, StringComparison.OrdinalIgnoreCase)
                ? resolved
                : "原设定的文件夹当前不可用，已改用：" + resolved;

        ResetButton.IsEnabled = !string.IsNullOrWhiteSpace(custom);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
        => Services.DownloadService.OpenDownloadsFolder();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Current.DownloadFolder = "";
        App.Settings.Save();
        Refresh();
    }
}
