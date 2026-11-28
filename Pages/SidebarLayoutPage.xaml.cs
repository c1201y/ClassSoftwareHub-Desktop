using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 侧边栏设置的分类入口（2026-11-28）。
/// 四类各是一页，这里只负责跳转；返回由外壳左上角的导航按钮处理。
/// </summary>
public sealed partial class SidebarLayoutPage : Page
{
    public SidebarLayoutPage()
    {
        InitializeComponent();
        Core.WheelRelay.Attach(this, PageScroll);
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || tag.Length == 0) return;

        App.MainWindow?.Shell?.NavigateTo(tag);
    }
}
