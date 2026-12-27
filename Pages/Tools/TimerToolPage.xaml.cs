using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

/// <summary>
/// 课堂计时器：倒计时 / 秒表，到点响铃（大字号方便投影）。
/// 倒计时与秒表的状态都在全局服务里（<see cref="Services.ClassroomTimer"/> /
/// <see cref="Services.ClassroomStopwatch"/>），与常用工具窗口共用，切换不断表。
/// </summary>
public sealed partial class TimerToolPage : Page
{
    private enum Mode { Countdown, Stopwatch }

    private readonly DispatcherQueueTimer _blink;
    private Mode _mode = Mode.Countdown;
    private long _totalMs = 5 * 60 * 1000;
    private bool _syncingMode;
    private bool _syncingTime;

    public TimerToolPage()
    {
        InitializeComponent();
        ApplySplit();
        BodyHost.SizeChanged += (_, _) => ApplySplit();
        PageScroll.SizeChanged += (_, _) => ApplySplit();
        ActualThemeChanged += (_, _) => SyncInputs();
        ProgressTrack.SizeChanged += (_, _) => UpdateDisplay();

        MinBox.ValueChanged += Duration_Changed;
        SecBox.ValueChanged += Duration_Changed;

        var pad = new Windows.Globalization.NumberFormatting.DecimalFormatter
        {
            IntegerDigits = 2,
            FractionDigits = 0,
        };
        MinBox.NumberFormatter = pad;
        SecBox.NumberFormatter = pad;

        _blink = DispatcherQueue.CreateTimer();
        _blink.Interval = TimeSpan.FromMilliseconds(450);
        _blink.IsRepeating = true;
        _blink.Tick += (_, _) =>
        {
            var next = Display.Opacity < 0.9 ? 1 : 0.35;
            Display.Opacity = next;
            MsText.Opacity = next;
        };

        // 标记列表直接绑定全局集合（悬浮窗那边打的标记也会出现在这里）
        MarkListView.ItemsSource = Services.ClassroomStopwatch.Marks;

        Loaded += (_, _) =>
        {
            Services.ClassroomTimer.Tick += OnGlobalTick;
            Services.ClassroomTimer.Reached += OnGlobalFinished;
            Services.ClassroomStopwatch.Tick += OnGlobalTick;
            Services.ClassroomStopwatch.Marks.CollectionChanged += OnMarksChanged;
            RestoreRunningState();
        };

        Unloaded += (_, _) =>
        {
            Services.ClassroomTimer.Tick -= OnGlobalTick;
            Services.ClassroomTimer.Reached -= OnGlobalFinished;
            Services.ClassroomStopwatch.Tick -= OnGlobalTick;
            Services.ClassroomStopwatch.Marks.CollectionChanged -= OnMarksChanged;
            _blink.Stop();
            Display.Opacity = 1;
            MsText.Opacity = 1;
        };

        _syncingTime = true;
        MinBox.Value = 5;
        SecBox.Value = 0;
        _syncingTime = false;
        ApplyTime();

        SetMode(Mode.Countdown, stopOthers: false);
        SyncAlarmButton();
    }

    private void ApplySplit()
    {
        Core.ResponsiveSplit.Apply(
            BodyHost, SplitGrid, DisplayHost, SettingsScroll,
            DisplayRow, SettingsRow, DisplayCol, SettingsCol,
            wideSplitMinHeight: 420);

        var narrow = BodyHost.ActualWidth > 0 && BodyHost.ActualWidth < Core.ResponsiveSplit.SingleColumnBelow;
        OuterGrid.MinHeight = narrow || PageScroll.ViewportHeight <= 0
            ? 0
            : Math.Max(0, PageScroll.ViewportHeight - 80);
    }

    private bool IsRunning => _mode == Mode.Countdown ? Services.ClassroomTimer.Running : Services.ClassroomStopwatch.Running;

    private bool IsFinished => _mode == Mode.Countdown && Services.ClassroomTimer.Finished;

    private void OpenPalette_Click(object sender, RoutedEventArgs e)
        => Views.ToolPaletteWindow.ShowTool("timer");

    // ══════════ 铃声 ══════════

    private void AlarmTest_Click(object sender, RoutedEventArgs e) => Services.TimerAlarm.Play();

    private async void AlarmPick_Click(object sender, RoutedEventArgs e) => await PickAlarmAsync();

    private void AlarmReset_Click(object sender, RoutedEventArgs e)
    {
        Services.TimerAlarm.CustomPath = string.Empty;
        SyncAlarmButton();
    }

    private async Task PickAlarmAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.MusicLibrary,
            };
            foreach (var ext in Services.TimerAlarm.Extensions) picker.FileTypeFilter.Add(ext);

            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            Services.TimerAlarm.CustomPath = file.Path;
            SyncAlarmButton();
            Services.TimerAlarm.Play();
        }
        catch (Exception ex)
        {
            Core.AppLog.Info("timer", "挑选铃声失败：" + ex.Message);
        }
    }

    private void SyncAlarmButton()
    {
        var name = Services.TimerAlarm.DisplayName;
        var custom = !string.IsNullOrWhiteSpace(Services.TimerAlarm.CustomPath);

        AlarmButton.Content = custom
            ? "铃声：" + (name.Length > 12 ? string.Concat(name.AsSpan(0, 12), "…") : name)
            : "自定义铃声";

        AlarmResetItem.IsEnabled = custom;

        ToolTipService.SetToolTip(AlarmButton, custom
            ? $"当前铃声：{name}\n单击可以换一个，或恢复默认。"
            : "换一个自己的到点铃声（默认用内置的那段）。");
    }

    // ══════════ 模式 ══════════

    private void ModeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingMode) return;
        SetMode((ModeBar.SelectedItem?.Tag as string) == "stopwatch" ? Mode.Stopwatch : Mode.Countdown, stopOthers: true);
    }

    private void SetMode(Mode mode, bool stopOthers)
    {
        if (stopOthers)
        {
            // 用户主动切模式：另一块表暂停（不清除状态与标记），避免两块表同时跑
            if (mode == Mode.Stopwatch) Services.ClassroomTimer.Pause();
            else Services.ClassroomStopwatch.Pause();
        }

        _mode = mode;
        _syncingMode = true;
        ModeBar.SelectedItem = mode == Mode.Countdown ? CountdownItem : StopwatchItem;
        _syncingMode = false;

        var countdown = mode == Mode.Countdown;
        SetupTitle.Visibility = countdown ? Visibility.Visible : Visibility.Collapsed;
        SetRow.Visibility = countdown ? Visibility.Visible : Visibility.Collapsed;
        StopwatchPanel.Visibility = countdown ? Visibility.Collapsed : Visibility.Visible;
        ProgressTrack.Visibility = countdown ? Visibility.Visible : Visibility.Collapsed;
        MarkButton.Visibility = countdown ? Visibility.Collapsed : Visibility.Visible;

        _blink.Stop();
        UpdateMarks();
        UpdateDisplay();
        SyncInputs();
    }

    private void StartPause_Click(object sender, RoutedEventArgs e)
    {
        if (_mode == Mode.Stopwatch)
        {
            if (Services.ClassroomStopwatch.Running) Services.ClassroomStopwatch.Pause();
            else Services.ClassroomStopwatch.Start();
            UpdateDisplay();
            SyncInputs();
            return;
        }

        if (Services.ClassroomTimer.Running)
        {
            Services.ClassroomTimer.Pause();
            UpdateDisplay();
            SyncInputs();
            return;
        }

        if (_totalMs <= 0) return;

        var remain = Services.ClassroomTimer.Finished || Services.ClassroomTimer.RemainingMs() <= 0
            ? _totalMs
            : Services.ClassroomTimer.RemainingMs();

        _blink.Stop();
        Services.TimerAlarm.Stop();
        Services.ClassroomTimer.Start(_totalMs, remain);
        Display.Opacity = 1;
        MsText.Opacity = 1;

        UpdateDisplay();
        SyncInputs();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_mode == Mode.Countdown) Services.ClassroomTimer.Reset();
        else Services.ClassroomStopwatch.Reset();

        _blink.Stop();
        Services.TimerAlarm.Stop();
        Display.Opacity = 1;
        MsText.Opacity = 1;
        UpdateDisplay();
        SyncInputs();
    }

    private void Mark_Click(object sender, RoutedEventArgs e)
    {
        Services.ClassroomStopwatch.AddMark();
        UpdateMarks();
    }

    private void OnMarksChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateMarks();

    private void UpdateMarks()
    {
        MarkEmptyText.Visibility = Services.ClassroomStopwatch.Marks.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag || !int.TryParse(tag, out var minutes)) return;
        SetMode(Mode.Countdown, stopOthers: true);
        _syncingTime = true;
        MinBox.Value = minutes;
        SecBox.Value = 0;
        _syncingTime = false;
        ApplyTime();
    }

    private void Duration_Changed(object sender, NumberBoxValueChangedEventArgs e)
    {
        if (_syncingTime) return;

        if (double.IsNaN(MinBox.Value) || double.IsNaN(SecBox.Value))
        {
            _syncingTime = true;
            if (double.IsNaN(MinBox.Value)) MinBox.Value = 0;
            if (double.IsNaN(SecBox.Value)) SecBox.Value = 0;
            _syncingTime = false;
        }

        ApplyTime();
    }

    private void ApplyTime()
    {
        if (_syncingTime) return;

        var minutes = double.IsNaN(MinBox.Value) ? 0 : MinBox.Value;
        var seconds = double.IsNaN(SecBox.Value) ? 0 : SecBox.Value;
        _totalMs = (long)Math.Max(0, (minutes * 60 + seconds) * 1000);

        if (!Services.ClassroomTimer.Running)
        {
            Services.ClassroomTimer.Configure(_totalMs);
            UpdateDisplay();
            SyncInputs();
        }
    }

    // ── 全局状态回调 ────────────────────────────────────────

    private void OnGlobalTick()
    {
        if (_mode == Mode.Countdown || _mode == Mode.Stopwatch) UpdateDisplay();
    }

    private void OnGlobalFinished()
    {
        if (_mode != Mode.Countdown) return;
        UpdateDisplay();
        SyncInputs();
        if (XamlRoot is not null) _blink.Start();
    }

    /// <summary>
    /// 回到本页时按全局状态接回来：秒表在跑/有标记就落秒表模式，倒计时在跑/到点就落倒计时模式。
    /// 从常用工具窗口「返回应用界面」时靠这一步保证计时与标记不断。
    /// </summary>
    private void RestoreRunningState()
    {
        if (Services.ClassroomStopwatch.Running
            || Services.ClassroomStopwatch.ElapsedMs() > 0
            || Services.ClassroomStopwatch.Marks.Count > 0)
        {
            SetMode(Mode.Stopwatch, stopOthers: false);
            return;
        }

        if (Services.ClassroomTimer.Running || Services.ClassroomTimer.Finished)
        {
            SetMode(Mode.Countdown, stopOthers: false);
            _syncingMode = true;
            ModeBar.SelectedItem = CountdownItem;
            _syncingMode = false;
            _totalMs = Services.ClassroomTimer.TotalMs;
            _syncingTime = true;
            MinBox.Value = _totalMs / 60000;
            SecBox.Value = _totalMs % 60000 / 1000;
            _syncingTime = false;
            if (Services.ClassroomTimer.Finished) _blink.Start();
            UpdateDisplay();
            SyncInputs();
        }
    }

    private void SyncInputs()
    {
        var running = IsRunning;
        MinBox.IsEnabled = !running;
        SecBox.IsEnabled = !running;
        foreach (var child in PresetRow.Children)
            if (child is Button b) b.IsEnabled = !running;

        if (!running) StartButton.IsEnabled = !(_mode == Mode.Countdown && _totalMs <= 0);

        Display.Opacity = 1;
        MsText.Opacity = 1;
        if (IsFinished)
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
        long ms = _mode == Mode.Countdown
            ? Services.ClassroomTimer.RemainingMs()
            : Services.ClassroomStopwatch.ElapsedMs();

        var safeMs = Math.Max(0, ms);
        var total = safeMs / 1000;
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        Display.Text = h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
        MsText.Text = $".{safeMs % 1000:000}";

        StartButton.Content = IsRunning ? "暂停" : (IsFinished ? "重新开始" : "开始");

        if (_mode == Mode.Countdown)
        {
            var totalMs = Services.ClassroomTimer.TotalMs;
            var pct = totalMs > 0 ? Math.Clamp((double)Services.ClassroomTimer.RemainingMs() / totalMs, 0, 1) : 0;
            var barWidth = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 520;
            ProgressFill.Width = barWidth * pct;
        }
    }
}
