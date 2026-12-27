using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services.Updating;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 从仓库回滚弹窗（2026-12-26）：与「版本记录」分开，直接列出可安装的版本。
/// 按当前更新通道取数：稳定通道只列正式版（最多 5 个）；预览通道列 5 个正式版 + 全部预览版。
/// 点击版本的「安装」后由外部先关闭本弹窗再确认安装。
/// </summary>
public sealed partial class RollbackDialog : ContentDialog
{
    private const int MaxStable = 5;
    private const int MaxPreviewFetch = 100;

    private readonly UpdateService _updater;
    private readonly UpdateChannel _channel;
    private readonly Action<UpdateRelease> _onPick;
    private bool _loaded;

    public RollbackDialog(UpdateService updater, UpdateChannel channel, Action<UpdateRelease> onPick)
    {
        InitializeComponent();
        _updater = updater;
        _channel = channel;
        _onPick = onPick;
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        Loaded += async (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ListScroll.MaxHeight = Math.Clamp(available - 260, 240, 430);

            if (_loaded) return;
            _loaded = true;
            await LoadAsync();
        };
    }

    private async Task LoadAsync()
    {
        try
        {
            // GetHistoryAsync 已按通道过滤：Stable 只返正式版，Insider 返正式版 + 预览版。
            // 稳定通道不请求预览版；预览通道才把预览版一并列出（不设条数上限）。
            var isPreview = _channel == UpdateChannel.Insider;
            var fetched = await _updater.GetHistoryAsync(
                isPreview ? UpdateChannel.Insider : UpdateChannel.Stable,
                isPreview ? MaxPreviewFetch : MaxStable);

            var releases = fetched.Where(r => !r.Prerelease).Take(MaxStable)
                .Concat(isPreview ? fetched.Where(r => r.Prerelease) : Enumerable.Empty<UpdateRelease>())
                .OrderByDescending(r => r.Version, new VersionCompareAdapter())
                .ThenByDescending(r => r.PublishedAt ?? DateTimeOffset.MinValue)
                .ToList();

            if (releases.Count == 0)
            {
                StatusText.Text = _updater.Source.IsConfigured
                    ? "没查到可回滚的版本。"
                    : "还没配置更新仓库地址。";
                return;
            }

            StatusText.Text = isPreview
                ? $"正式版最多 {MaxStable} 个，预览版不限 · 共 {releases.Count} 个版本"
                : $"正式版最多 {MaxStable} 个 · 共 {releases.Count} 个版本";
            foreach (var release in releases)
                ListPanel.Children.Add(BuildRow(release));
        }
        catch (Exception ex)
        {
            StatusText.Text = "加载失败：" + ex.Message;
        }
        finally
        {
            Ring.IsActive = false;
            Ring.Visibility = Visibility.Collapsed;
        }
    }

    private UIElement BuildRow(UpdateRelease release)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var date = release.PublishedAt?.ToLocalTime().ToString("yyyy-MM-dd") ?? "";
        var size = release.Primary?.SizeText ?? "";
        var badge = release.Prerelease ? "Insider" : "正式版";

        var info = new StackPanel { Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = $"{release.Tag}   [{badge}]",
            TextWrapping = TextWrapping.Wrap,
        });
        info.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", new[] { date, size }.Where(s => s.Length > 0)),
            FontSize = 12,
            Opacity = 0.65,
        });

        var install = new Button { Content = "安装", VerticalAlignment = VerticalAlignment.Center };
        install.Click += (_, _) => _onPick(release);

        Grid.SetColumn(info, 0);
        Grid.SetColumn(install, 1);
        row.Children.Add(info);
        row.Children.Add(install);
        return row;
    }

    private sealed class VersionCompareAdapter : IComparer<string>
    {
        public int Compare(string? x, string? y) => VersionCompare.Compare(x, y);
    }
}
