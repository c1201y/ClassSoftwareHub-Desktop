using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Views.Palette;

/// <summary>
/// 浮窗版课堂计时器：时分秒设定 + 大号倒计时 + 进度条 + 半圆角开始/重置。
/// 状态与主界面「课堂计时器」共用 <see cref="Services.ClassroomTimer"/>，
/// 中途返回应用界面或切回工具窗口都不停表；已去掉全屏。
/// </summary>
public sealed partial class MiniTimer : UserControl
{
    private readonly DispatcherQueueTimer _blink;
    private bool _suppressTime;

    public MiniTimer()
    {
        InitializeComponent();

        ActualThemeChanged += (_, _) => SyncInputs();

        _blink = DispatcherQueue.CreateTimer();
        _blink.Interval = TimeSpan.FromMilliseconds(450);
        _blink.IsRepeating = true;
        _blink.Tick += (_, _) =>
        {
            var next = Display.Opacity < 0.9 ? 1 : 0.35;
            Display.Opacity = next;
            MsText.Opacity = next;
        };

        for (var i = 0; i < 24; i++) HourBox.Items.Add(i);
        for (var i = 0; i < 60; i++) { MinuteBox.Items.Add(i); SecondBox.Items.Add(i); }
        HourBox.SelectionChanged += (_, _) => TimeSettingChanged();
        MinuteBox.SelectionChanged += (_, _) => TimeSettingChanged();
        SecondBox.SelectionChanged += (_, _) => TimeSettingChanged();

        _suppressTime = true;
        HourBox.SelectedIndex = 0;
        MinuteBox.SelectedIndex = 5;
        SecondBox.SelectedIndex = 0;
        _suppressTime = false;

        // 全局时长如果已被主界面设过，就按它回填；否则用默认 5 分钟初始化全局状态
        var total = Services.ClassroomTimer.TotalMs;
        if (total <= 0)
        {
            Services.ClassroomTimer.Configure(5 * 60 * 1000);
            total = 5 * 60 * 1000;
        }
        SyncInputsFromMs(total);

        Loaded += (_, _) =>
        {
            Services.ClassroomTimer.Tick += OnGlobalTick;
            Services.ClassroomTimer.Reached += OnGlobalFinished;
            UpdateDisplay();
            SyncInputs();
        };
        Unloaded += (_, _) =>
        {
            Services.ClassroomTimer.Tick -= OnGlobalTick;
            Services.ClassroomTimer.Reached -= OnGlobalFinished;
            _blink.Stop();
        };

        UpdateDisplay();
        SyncInputs();
    }

    private void SyncInputsFromMs(long ms)
    {
        var total = Math.Max(0, ms / 1000);
        _suppressTime = true;
        HourBox.SelectedIndex = (int)Math.Min(23, total / 3600);
        MinuteBox.SelectedIndex = (int)Math.Min(59, total % 3600 / 60);
        SecondBox.SelectedIndex = (int)Math.Min(59, total % 60);
        _suppressTime = false;
    }

    private void TimeSettingChanged()
    {
        if (_suppressTime || Services.ClassroomTimer.Running) return;

        var h = Math.Max(0, HourBox.SelectedIndex);
        var m = Math.Max(0, MinuteBox.SelectedIndex);
        var s = Math.Max(0, SecondBox.SelectedIndex);
        var totalMs = Math.Max(0, (h * 3600L + m * 60L + s) * 1000);
        Services.ClassroomTimer.Configure(totalMs);

        _blink.Stop();
        UpdateDisplay();
        SyncInputs();
    }

    /// <summary>浮窗收起：停掉到点闪烁；全局倒计时继续走，回来接着显示。</summary>
    public void Pause()
    {
        _blink.Stop();
        Display.Opacity = 1;
        MsText.Opacity = 1;
    }

    /// <summary>浮窗再打开：按全局状态重刷显示。</summary>
    public void Resume()
    {
        UpdateDisplay();
        SyncInputs();
    }

    private void StartPause_Click(object sender, RoutedEventArgs e)
    {
        if (Services.ClassroomTimer.Running)
        {
            Services.ClassroomTimer.Pause();
            UpdateDisplay();
            SyncInputs();
            return;
        }

        var total = Services.ClassroomTimer.TotalMs;
        if (total <= 0) return;

        var remain = Services.ClassroomTimer.Finished || Services.ClassroomTimer.RemainingMs() <= 0
            ? total
            : Services.ClassroomTimer.RemainingMs();

        _blink.Stop();
        Services.TimerAlarm.Stop();
        Services.ClassroomTimer.Start(total, remain);
        Display.Opacity = 1;
        MsText.Opacity = 1;
        UpdateDisplay();
        SyncInputs();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _blink.Stop();
        Services.TimerAlarm.Stop();
        Services.ClassroomTimer.Reset();
        UpdateDisplay();
        SyncInputs();
    }

    private void OnGlobalTick() => UpdateDisplay();

    private void OnGlobalFinished()
    {
        UpdateDisplay();
        SyncInputs();
        if (XamlRoot is not null) _blink.Start();
    }

    private void SyncInputs()
    {
        var running = Services.ClassroomTimer.Running;
        HourBox.IsEnabled = !running;
        MinuteBox.IsEnabled = !running;
        SecondBox.IsEnabled = !running;
        StartButton.IsEnabled = Services.ClassroomTimer.TotalMs > 0 || running;

        Display.Opacity = 1;
        MsText.Opacity = 1;
        if (Services.ClassroomTimer.Finished)
        {
            var accent = Services.ThemeBrush.AccentText(this);
            Display.Foreground = accent;
            MsText.Foreground = accent;
        }
        else
        {
            Display.ClearValue(TextBlock.ForegroundProperty);
            MsText.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private void UpdateDisplay()
    {
        var safeMs = Math.Max(0, Services.ClassroomTimer.RemainingMs());
        var total = safeMs / 1000;
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        Display.Text = h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
        MsText.Text = $".{safeMs % 1000:000}";

        var running = Services.ClassroomTimer.Running;
        var finished = Services.ClassroomTimer.Finished;
        StartButton.Content = running ? "暂停" : (finished ? "重新开始" : "开始");

        var totalMs = Services.ClassroomTimer.TotalMs;
        var pct = totalMs > 0 ? Math.Clamp((double)safeMs / totalMs, 0, 1) : 0;
        Bar.Value = pct * 100;
    }
}
