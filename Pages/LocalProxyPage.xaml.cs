using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.LocalProxy;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 「GitHub 本地加速」页（2026-12-26 控制台风格改版）：
/// 总开关（控制加速服务启停，设置 →「Mercury 前瞻功能 → 本地反代」决定本页是否出现）→ 加速模式（下拉）→ 加速日志 → 流量统计；
/// 技术细节收进标题旁的 ⓘ 弹窗。每秒刷新一次状态、日志与统计。
/// </summary>
public sealed partial class LocalProxyPage : Page
{
    private readonly DispatcherQueueTimer _timer;

    /// <summary>构造期铺初值会触发开关 / 单选事件，铺完初值再放行。</summary>
    private bool _ready;

    /// <summary>程序性回写开关 / 单选状态时置位，防止把回写当成用户操作。</summary>
    private bool _syncing;

    private long _logVersion = -1;
    private string _modeError = "";

    public LocalProxyPage()
    {
        InitializeComponent();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(1000);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Refresh();

        Refresh();
        _ready = true;

        Loaded += (_, _) =>
        {
            Refresh();
            _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    // ── 状态刷新 ─────────────────────────────────────────────────────────

    private void Refresh()
    {
        var enabled = LocalProxyService.IsEnabled;
        var mode = LocalProxyService.Mode;
        var isGlobal = mode == LocalProxyModes.Global;
        var running = isGlobal ? ProxyHelperClient.IsRunning : LocalProxyService.IsRunning;

        _syncing = true;
        MasterSwitch.IsOn = enabled;
        var wantIndex = isGlobal ? 1 : 0;
        if (ModeCombo.SelectedIndex != wantIndex) ModeCombo.SelectedIndex = wantIndex;
        _syncing = false;
        ModeCard.IsEnabled = enabled;

        StatusText.Text = BuildStatusText(enabled, running, isGlobal);
        ModeDescText.Text = isGlobal
            ? "本机浏览器等程序访问 GitHub 时同样走加速，启用时需要确认系统授权。"
            : "仅本软件的更新与下载走加速，不影响其他程序。";
        SetBar(GlobalNoticeBar, enabled && running && isGlobal);

        RefreshErrorBar(enabled, running, isGlobal);
        RefreshStats();
        RefreshLog();
    }

    private static string BuildStatusText(bool enabled, bool running, bool isGlobal)
    {
        if (!enabled) return "已关闭";
        if (isGlobal)
        {
            if (!running) return "未运行 · 全局加速需要系统授权后启用";
            return "运行中 · 全局加速";
        }
        if (!running) return "未运行 · 请求暂走直连";
        return "运行中 · 软件加速";
    }

    private static void SetBar(InfoBar bar, bool open)
    {
        // InfoBar 关闭时仍会在布局里留一条高度，导致相邻卡片之间出现大空隙；显隐与开关一起切。
        bar.IsOpen = open;
        bar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshErrorBar(bool enabled, bool running, bool isGlobal)
    {
        if (_modeError.Length > 0)
        {
            ErrorBar.Title = "无法启用全局加速";
            ErrorBar.Message = _modeError;
            SetBar(ErrorBar, true);
            return;
        }

        if (enabled && !running)
        {
            if (isGlobal)
            {
                ErrorBar.Title = "全局加速未启用";
                ErrorBar.Message = string.IsNullOrWhiteSpace(ProxyHelperClient.LastError)
                    ? "切换到全局加速需要确认系统授权；取消授权时不会启动。"
                    : ProxyHelperClient.LastError;
                SetBar(ErrorBar, true);
                return;
            }

            var reason = LocalProxyService.LastFailureReason;
            ErrorBar.Title = "加速服务未能启动";
            ErrorBar.Message = "当前请求已自动改走直连。" + (string.IsNullOrWhiteSpace(reason) ? "" : "原因：" + reason);
            SetBar(ErrorBar, true);
            return;
        }

        SetBar(ErrorBar, false);
    }

    private void RefreshStats()
    {
        var totals = LocalProxyMetrics.Current.GetTotals();

        MetricRequests.Text = totals.Requests.ToString("N0");
        MetricRate.Text = totals.Requests > 0
            ? (totals.Success * 100.0 / totals.Requests).ToString("0.#") + "%"
            : "—";
        MetricBytes.Text = LocalProxyLog.FormatBytes(totals.Bytes);
        MetricLatency.Text = totals.Success > 0 ? totals.AvgTotalMs.ToString("0") + " ms" : "—";

        StatsDetailText.Text = totals.Requests == 0
            ? "本次运行尚无请求记录。"
            : $"成功 {totals.Success} · 失败 {totals.Failure} · 重试 {totals.Retries} · 熔断 {totals.CircuitBreaker} · 直连回落 {totals.DirectFallbacks} · 平均首包 {totals.AvgFirstByteMs:0} ms";
    }

    private void RefreshLog()
    {
        var version = LocalProxyLog.Version;
        if (version == _logVersion) return;
        _logVersion = version;

        var entries = LocalProxyLog.Snapshot();
        LogCountText.Text = entries.Count == 0 ? "暂无日志" : $"最近 {entries.Count} 条";
        LogText.Blocks.Clear();

        var paragraph = new Paragraph();
        if (entries.Count == 0)
        {
            paragraph.Inlines.Add(new Run
            {
                Text = "暂无加速日志。",
                Foreground = ThemeBrush.Get(this, "TextFillColorTertiaryBrush"),
            });
        }
        else
        {
            var timeBrush = ThemeBrush.Get(this, "TextFillColorTertiaryBrush");
            var infoBrush = ThemeBrush.Get(this, "TextFillColorSecondaryBrush");
            var warnBrush = ThemeBrush.Get(this, "SystemFillColorCautionBrush");
            var errorBrush = ThemeBrush.Get(this, "SystemFillColorCriticalBrush");
            var mono = new FontFamily("Consolas");

            foreach (var entry in entries)
            {
                paragraph.Inlines.Add(new Run
                {
                    Text = entry.Time.ToString("HH:mm:ss") + "  ",
                    FontFamily = mono,
                    Foreground = timeBrush,
                });
                paragraph.Inlines.Add(new Run
                {
                    Text = entry.Text,
                    Foreground = entry.Level == "错误" ? errorBrush : entry.Level == "警告" ? warnBrush : infoBrush,
                });
                paragraph.Inlines.Add(new LineBreak());
            }
        }

        LogText.Blocks.Add(paragraph);
        try { LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null, disableAnimation: true); } catch { }
    }

    // ── 交互 ─────────────────────────────────────────────────────────────

    private async void MasterSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncing) return;

        var on = MasterSwitch.IsOn;
        _modeError = "";

        if (!on)
        {
            // 只关加速服务；页面与导航项是否出现由「设置 → Mercury 前瞻功能」决定。
            App.Settings.Current.LocalProxyEnabled = false;
            App.Settings.Save();
            await ProxyHelperClient.StopAsync();
            _modeError = ProxyHelperClient.LastError;
            LocalProxyService.SetMode(LocalProxyModes.Software);
            LocalProxyService.Sync();
            Refresh();
            return;
        }

        App.Settings.Current.LocalProxyEnabled = true;
        App.Settings.Save();
        LocalProxyService.StartIfEnabled(startGlobalHelper: false);

        if (LocalProxyService.IsGlobalMode)
        {
            // 总开关打开时若停在全局加速，仍需单独授权辅助进程；取消授权则总开关退回关闭。
            StatusText.Text = "正在等待系统授权启动全局加速…";
            var ok = await ProxyHelperClient.StartAsync();
            if (!ok)
            {
                App.Settings.Current.LocalProxyEnabled = false;
                App.Settings.Save();
                LocalProxyService.Sync();
                _modeError = string.IsNullOrWhiteSpace(ProxyHelperClient.LastError)
                    ? "全局加速未能启动。"
                    : ProxyHelperClient.LastError;
            }
        }

        Refresh();
    }

    private async void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing) return;

        var wantGlobal = ModeCombo.SelectedIndex == 1;
        var target = wantGlobal ? LocalProxyModes.Global : LocalProxyModes.Software;
        if (string.Equals(LocalProxyService.Mode, target, StringComparison.Ordinal)) return;

        _modeError = "";
        if (!LocalProxyService.IsEnabled)
        {
            // 总开关关闭时模式选择不生效（卡片本身已禁用，这里兜底）。
            SyncModeSelection();
            return;
        }

        if (wantGlobal)
        {
            if (!await ConfirmGlobalAsync())
            {
                SyncModeSelection();
                return;
            }

            // 全局加速由单独提权的辅助进程做 hosts + 80/443 反向代理；主程序仍然是普通权限。
            StatusText.Text = "正在等待系统授权启动全局加速…";
            var ok = await ProxyHelperClient.StartAsync();
            if (!ok)
            {
                _modeError = string.IsNullOrWhiteSpace(ProxyHelperClient.LastError)
                    ? "全局加速未能启动。"
                    : ProxyHelperClient.LastError;
                SyncModeSelection();
                Refresh();
                return;
            }
        }
        else
        {
            await ProxyHelperClient.StopAsync();
            _modeError = ProxyHelperClient.LastError;
        }

        LocalProxyService.SetMode(target);
        Refresh();
    }

    private async Task<bool> ConfirmGlobalAsync()
    {
        try
        {
            var dialog = new Views.LocalProxyGlobalDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("LocalProxyPage", "Pages/LocalProxyPage.xaml.cs:ConfirmGlobalAsync", ex);
            return false;
        }
    }

    private void SyncModeSelection()
    {
        _syncing = true;
        ModeCombo.SelectedIndex = LocalProxyService.Mode == LocalProxyModes.Global ? 1 : 0;
        _syncing = false;
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LocalProxyLog.Clear();
        _logVersion = -1;
        RefreshLog();
    }

    private async void OpenInfo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Views.LocalProxyInfoDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("LocalProxyPage", "Pages/LocalProxyPage.xaml.cs:OpenInfo_Click", ex);
        }
    }

    private void ClearStats_Click(object sender, RoutedEventArgs e)
    {
        LocalProxyMetrics.Current.Reset();
        Refresh();
    }
}
