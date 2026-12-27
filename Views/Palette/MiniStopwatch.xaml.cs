using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views.Palette;

/// <summary>
/// 浮窗版秒表：左 4/5 正常秒表 + 右 1/5 标记结果列表，去掉全屏。
/// 状态与标记和主界面「课堂计时器 → 秒表」共用 <see cref="Services.ClassroomStopwatch"/>，
/// 中途返回应用界面或切回工具窗口都不停表。
/// </summary>
public sealed partial class MiniStopwatch : UserControl
{
    public MiniStopwatch()
    {
        InitializeComponent();

        MarkListView.ItemsSource = Services.ClassroomStopwatch.Marks;

        Loaded += (_, _) =>
        {
            Services.ClassroomStopwatch.Tick += OnGlobalTick;
            Services.ClassroomStopwatch.Marks.CollectionChanged += OnMarksChanged;
            UpdateDisplay();
            UpdateMarks();
        };
        Unloaded += (_, _) =>
        {
            Services.ClassroomStopwatch.Tick -= OnGlobalTick;
            Services.ClassroomStopwatch.Marks.CollectionChanged -= OnMarksChanged;
        };

        UpdateDisplay();
        UpdateMarks();
    }

    private void StartPause_Click(object sender, RoutedEventArgs e)
    {
        if (Services.ClassroomStopwatch.Running) Services.ClassroomStopwatch.Pause();
        else Services.ClassroomStopwatch.Start();
        UpdateDisplay();
    }

    private void Mark_Click(object sender, RoutedEventArgs e)
    {
        Services.ClassroomStopwatch.AddMark();
        UpdateMarks();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Services.ClassroomStopwatch.Reset();
        UpdateDisplay();
        UpdateMarks();
    }

    /// <summary>浮窗收起：只停本地刷新；全局秒表继续走。</summary>
    public void Pause() => UpdateDisplay();

    /// <summary>浮窗再打开：按全局状态重刷。</summary>
    public void Resume()
    {
        UpdateDisplay();
        UpdateMarks();
    }

    private void OnGlobalTick() => UpdateDisplay();

    private void OnMarksChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateMarks();

    private void UpdateMarks()
    {
        MarkEmptyText.Visibility = Services.ClassroomStopwatch.Marks.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateDisplay()
    {
        var ms = Services.ClassroomStopwatch.ElapsedMs();
        var hours = ms / 3_600_000;
        var minutes = ms % 3_600_000 / 60_000;
        var seconds = ms % 60_000 / 1000;
        var hundredths = ms % 1000 / 10;

        TimeText.Text = hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes:00}:{seconds:00}";
        CsText.Text = $".{hundredths:00}";

        var running = Services.ClassroomStopwatch.Running;
        StartButton.Content = running ? "暂停" : (ms > 0 ? "继续" : "开始");
        StateText.Text = running ? "计时中" : (ms > 0 ? "已暂停" : "未开始");
    }
}
