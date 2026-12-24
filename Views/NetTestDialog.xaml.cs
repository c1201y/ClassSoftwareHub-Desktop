using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 关于页「链接测速」弹窗：展示 <see cref="NetDiagnostics"/> 的检测结果。
/// 只在用户点击「开始检测」后联网；关闭弹窗会取消尚未完成的探测。
/// </summary>
public sealed partial class NetTestDialog : ContentDialog
{
    private readonly Dictionary<string, TextBlock> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NetCheckOutcome?> _outcomes = new(StringComparer.Ordinal);
    private CancellationTokenSource? _cts;
    private bool _running;

    public NetTestDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        BuildRows();

        // XamlRoot.Size 是物理像素，除以缩放比例才是 DIP；扣掉标题与底部按钮后给列表留高度。
        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            ResultsScroll.MaxHeight = Math.Clamp(available - 320, 220, 460);
        };

        Closed += (_, _) =>
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        };
    }

    private static string KeyOf(NetCheckTarget target) => target.Group + "/" + target.Name;

    private void BuildRows()
    {
        string? lastGroup = null;
        foreach (var target in NetDiagnostics.Targets)
        {
            if (!string.Equals(lastGroup, target.Group, StringComparison.Ordinal))
            {
                ResultsPanel.Children.Add(new TextBlock
                {
                    Text = target.Group,
                    Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                    Margin = new Thickness(0, ResultsPanel.Children.Count == 0 ? 0 : 8, 0, 2),
                });
                lastGroup = target.Group;
            }

            var value = new TextBlock
            {
                Text = "待检测",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush.Get(ResultsPanel, "TextFillColorSecondaryBrush"),
            };

            var card = new SettingsCard
            {
                Header = target.Name,
                IsActionIconVisible = false,
                Content = value,
            };
            if (!string.IsNullOrEmpty(target.Description))
            {
                card.Description = new TextBlock
                {
                    Text = target.Description,
                    TextWrapping = TextWrapping.Wrap,
                    Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                    Foreground = ThemeBrush.Get(ResultsPanel, "TextFillColorSecondaryBrush"),
                };
            }

            ResultsPanel.Children.Add(card);
            _rows[KeyOf(target)] = value;
            _outcomes[KeyOf(target)] = null;
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        _running = true;

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        StartButton.IsEnabled = false;
        StartButton.Content = "检测中…";
        BusyRing.IsActive = true;
        SummaryText.Text = "正在检测，请稍候…";

        var pendingBrush = ThemeBrush.Get(ResultsPanel, "TextFillColorSecondaryBrush");
        foreach (var row in _rows.Values)
        {
            row.Text = "检测中…";
            row.Foreground = pendingBrush;
        }
        foreach (var key in _outcomes.Keys.ToList()) _outcomes[key] = null;

        var total = NetDiagnostics.Targets.Count;
        var done = 0;

        try
        {
            await NetDiagnostics.RunAsync(result =>
            {
                // 回调可能来自线程池：切回 UI 线程再改控件。
                DispatcherQueue.TryEnqueue(() =>
                {
                    Apply(result);
                    done++;
                    if (!token.IsCancellationRequested && done < total)
                        SummaryText.Text = $"正在检测（{done}/{total}）…";
                });
            }, token);

            if (!token.IsCancellationRequested)
            {
                int good = 0, slow = 0, failed = 0;
                foreach (var outcome in _outcomes.Values)
                {
                    switch (outcome)
                    {
                        case NetCheckOutcome.Good: good++; break;
                        case NetCheckOutcome.Slow: slow++; break;
                        default: failed++; break;
                    }
                }

                SummaryText.Text = $"检测完成：{good} 项正常，{slow} 项较慢，{failed} 项不可用";
                StartButton.Content = "重新检测";
            }
        }
        catch (OperationCanceledException)
        {
            // 关闭弹窗取消：不再回写界面。
        }
        catch (Exception ex)
        {
            AppLog.Warn("net-test", "链接测速执行失败：" + ex.Message);
            SummaryText.Text = "检测中断，请稍后重试。";
            StartButton.Content = "重新检测";
        }
        finally
        {
            _running = false;
            if (!token.IsCancellationRequested)
            {
                BusyRing.IsActive = false;
                StartButton.IsEnabled = true;
                if (StartButton.Content as string == "检测中…") StartButton.Content = "开始检测";
            }
        }
    }

    private void Apply(NetCheckResult result)
    {
        if (!_rows.TryGetValue(result.Group + "/" + result.Name, out var row)) return;

        _outcomes[result.Group + "/" + result.Name] = result.Outcome;
        row.Text = result.Text;
        row.Foreground = ThemeBrush.Get(row, result.Outcome switch
        {
            NetCheckOutcome.Good => "SystemFillColorSuccessBrush",
            NetCheckOutcome.Slow => "SystemFillColorCautionBrush",
            _ => "SystemFillColorCriticalBrush",
        });
    }
}
