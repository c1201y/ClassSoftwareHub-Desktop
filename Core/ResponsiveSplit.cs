using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 左右 3:2 分栏的窄窗自适应：窗口够宽时左展示 / 右设置并排，
/// 窄于 <see cref="SingleColumnBelow"/> 时自动合成单列（展示在上、设置在下）。
/// 整页只有一个原生 ScrollViewer，滚轮交给系统原生处理，不做转发接力。
/// </summary>
public static class ResponsiveSplit
{
    /// <summary>页面内容宽度低于此值（DIP）时合并为单列。</summary>
    public const double SingleColumnBelow = 980;

    public static void Apply(
        FrameworkElement host,
        Grid split,
        FrameworkElement display,
        FrameworkElement settings,
        RowDefinition displayRow,
        RowDefinition settingsRow,
        ColumnDefinition displayCol,
        ColumnDefinition settingsCol,
        double wideSettingsMinWidth = 360,
        double threshold = SingleColumnBelow,
        double wideSplitMinHeight = 0)
    {
        if (host.ActualWidth <= 0) return;

        var narrow = host.ActualWidth < threshold;
        split.ColumnSpacing = narrow ? 0 : 24;
        split.RowSpacing = narrow ? 20 : 0;
        split.MinHeight = narrow ? 0 : wideSplitMinHeight;

        if (narrow)
        {
            displayCol.Width = new GridLength(1, GridUnitType.Star);
            settingsCol.Width = new GridLength(0);
            settingsCol.MinWidth = 0;
            displayRow.Height = GridLength.Auto;
            settingsRow.Height = GridLength.Auto;

            Grid.SetRow(display, 0);
            Grid.SetColumn(display, 0);
            Grid.SetColumnSpan(display, 2);
            Grid.SetRow(settings, 1);
            Grid.SetColumn(settings, 0);
            Grid.SetColumnSpan(settings, 2);
        }
        else
        {
            displayCol.Width = new GridLength(3, GridUnitType.Star);
            settingsCol.Width = new GridLength(2, GridUnitType.Star);
            settingsCol.MinWidth = wideSettingsMinWidth;
            displayRow.Height = new GridLength(1, GridUnitType.Star);
            settingsRow.Height = GridLength.Auto;

            Grid.SetRow(display, 0);
            Grid.SetColumn(display, 0);
            Grid.SetColumnSpan(display, 1);
            Grid.SetRow(settings, 0);
            Grid.SetColumn(settings, 1);
            Grid.SetColumnSpan(settings, 1);
        }
    }
}
