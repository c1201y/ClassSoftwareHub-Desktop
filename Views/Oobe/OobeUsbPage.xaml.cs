using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views.Oobe;

/// <summary>
/// 第 7 步：U 盘工具（2026-12-29 新增）。
/// 只改草稿；USB 接口位置不进向导，收尾时在 ApplySettings 里一次写盘。
/// </summary>
public sealed partial class OobeUsbPage : Page
{
    private bool _loading;

    public OobeUsbPage()
    {
        InitializeComponent();

        _loading = true;
        var draft = OobeSession.Current!.Draft;
        FlyoutSwitch.IsOn = draft.UsbFlyoutEnabled;
        RecentSwitch.IsOn = draft.UsbRecentFilesEnabled;
        BubbleSizeBox.SelectedIndex = draft.UsbBubbleSize switch
        {
            "large" => 2,
            "medium" => 1,
            _ => 0,
        };
        PortReminderSwitch.IsOn = draft.UsbPortReminderEnabled;
        _loading = false;

        UpdateEnabledState();
    }

    private OobeDraft? Draft => OobeSession.Current?.Draft;

    private void Flyout_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var draft = Draft;
        if (draft is not null) draft.UsbFlyoutEnabled = FlyoutSwitch.IsOn;
        UpdateEnabledState();
    }

    private void Recent_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var draft = Draft;
        if (draft is not null) draft.UsbRecentFilesEnabled = RecentSwitch.IsOn;
    }

    private void BubbleSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        var draft = Draft;
        if (draft is null) return;

        draft.UsbBubbleSize = BubbleSizeBox.SelectedIndex switch
        {
            2 => "large",
            1 => "medium",
            _ => "small",
        };
    }

    private void PortReminder_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var draft = Draft;
        if (draft is not null) draft.UsbPortReminderEnabled = PortReminderSwitch.IsOn;
    }

    /// <summary>浮窗关掉时，最近文档与气泡大小没有展示场景，置灰（值保留）。</summary>
    private void UpdateEnabledState()
    {
        RecentCard.IsEnabled = FlyoutSwitch.IsOn;
        BubbleSizeCard.IsEnabled = FlyoutSwitch.IsOn;
    }
}
