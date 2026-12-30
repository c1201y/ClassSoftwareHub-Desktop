using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views.Oobe;

/// <summary>
/// 第 5 步：侧边栏设置（2026-12-29 精简）。
/// 只改草稿，真正的落盘（含侧边栏重建）留到窗口收尾。
/// </summary>
public sealed partial class OobeSidebarPage : Page
{
    private bool _loading;

    public OobeSidebarPage()
    {
        InitializeComponent();

        _loading = true;
        var draft = OobeSession.Current!.Draft;
        SidebarSwitch.IsOn = draft.SidebarEnabled;
        SelectTag(ModeCombo, draft.SidebarMode == "free" ? "free" : "dock");
        SelectTag(GapCombo, new[] { 0, 2, 4, 6, 10, 16 }.Contains(draft.SidebarCollapsedGap)
            ? draft.SidebarCollapsedGap.ToString()
            : "6");
        _loading = false;

        UpdateModeHint();
    }

    private OobeDraft? Draft => OobeSession.Current?.Draft;

    private static void SelectTag(ComboBox combo, string tag)
    {
        var item = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == tag);
        combo.SelectedItem = item ?? combo.Items.OfType<ComboBoxItem>().First();
    }

    private void Sidebar_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var draft = Draft;
        if (draft is not null) draft.SidebarEnabled = SidebarSwitch.IsOn;
    }

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ModeCombo.SelectedItem is not ComboBoxItem { Tag: string mode }) return;

        var draft = Draft;
        if (draft is null) return;

        draft.SidebarMode = mode == "free" ? "free" : "dock";
        UpdateModeHint();
    }

    private void Gap_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (GapCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;

        var draft = Draft;
        if (draft is not null) draft.SidebarCollapsedGap = int.TryParse(tag, out var gap) ? gap : 6;
    }

    private void UpdateModeHint()
    {
        ModeHint.Text = Draft?.SidebarMode == "free"
            ? "侧边栏可吸附屏幕任意一条边；贴上边或下边时呈横条。"
            : "侧边栏只吸附屏幕左右两条边，可选左右同时显示。";
    }
}
