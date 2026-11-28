using System;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 侧边栏工具设置：截图保存与关机方式（2026-11-28 从侧边布局页拆出）。
/// </summary>
public sealed partial class SidebarToolsPage : Page
{
    private bool _toolSync = true;

    public SidebarToolsPage()
    {
        InitializeComponent();

        Core.WheelRelay.Attach(this, PageScroll);

        Loaded += (_, _) =>
        {
            var s = App.Settings.Current;

            _toolSync = true;
            try
            {
                ShotAutoSaveSwitch.IsOn = s.ShotAutoSave;
                ShutdownModeCombo.SelectedIndex = s.ShutdownMode == "shutdown" ? 1 : 0;
            }
            finally
            {
                _toolSync = false;
            }

            RefreshShotDir();
        };
    }

    private void ShutdownMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_toolSync) return;
        if (ShutdownModeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string mode) return;

        App.Settings.Current.ShutdownMode = mode;
        App.Settings.Save();
    }

    private void ShotAutoSave_Toggled(object sender, RoutedEventArgs e)
    {
        if (_toolSync) return;
        App.Settings.Current.ShotAutoSave = ShotAutoSaveSwitch.IsOn;
        App.Settings.Save();
        RefreshShotDir();
    }

    private void RefreshShotDir()
    {
        var dir = Services.ShotSaver.DirSetting();
        var custom = !string.IsNullOrWhiteSpace(App.Settings.Current.ShotSaveDir);
        ShotDirText.Text = custom ? dir : $"{dir}（默认：桌面）";
    }

    private async void ShotDir_Change_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop,
            };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;

            App.Settings.Current.ShotSaveDir = folder.Path;
            App.Settings.Save();
            RefreshShotDir();
        }
        catch (Exception ex)
        {
            Services.ScreenCapture.Log("选截图目录失败: " + ex.Message);
        }
    }

    private void ShotDir_Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Services.ShotSaver.Dir();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Services.ScreenCapture.Log("打开截图目录失败: " + ex.Message);
        }
    }

    private void ShotDir_Reset_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Current.ShotSaveDir = "";
        App.Settings.Save();
        RefreshShotDir();
    }
}
