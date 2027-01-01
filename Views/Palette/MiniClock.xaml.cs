using System;
using System.Collections.Generic;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ClassSoftwareHub.Desktop.Views.Palette;

/// <summary>
/// 浮窗版时钟：左侧外观预览 + 右侧列表样预设选择 + 下方「启用全屏」。
/// 外观遵循「上次的样子」（<see cref="ClockPresetStore"/>）：上次在用某套预设就按那套画，
/// 上次没用预设就保持那个自定义外观 —— 不会因为开一下浮窗就把工具页里调好的样子顶掉。
/// 打开全屏时自动收起浮窗，避免挡住全屏内容。
/// </summary>
public sealed partial class MiniClock : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private readonly ClockSettings _settings = new();
    private readonly List<ClockPreset> _presets = new();
    private string _activePreset = "";
    private bool _syncingPreset;

    public MiniClock()
    {
        InitializeComponent();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Tick(force: false);

        ActualThemeChanged += (_, _) => ApplyAppearance();

        Reload();
        _timer.Start();
    }

    /// <summary>浮窗收起时停表（省电省内存，收起状态下没人看）。</summary>
    public void Pause() => _timer.Stop();

    /// <summary>浮窗再打开时恢复。⚠️ 顺手重读一次外观 —— 用户可能刚在工具页里换过预设、调过底色。</summary>
    public void Resume()
    {
        Reload();
        _timer.Start();
    }

    /// <summary>
    /// 把外观与预设列表从存档读回来。
    /// ⚠️ 判据跟工具页完全一致（<c>LastUsedPreset</c>）：上次在用某套预设 → 按那套铺；
    /// 上次没用预设 → 按 <c>LastUsed</c> 那个外观铺，**不强行套任何预设**。两边算法要一起改。
    /// </summary>
    public void Reload()
    {
        var data = ClockPresetStore.Load();
        _presets.Clear();
        _presets.AddRange(data.Presets);

        var active = _presets.Find(p =>
            !string.IsNullOrEmpty(data.LastUsedPreset)
            && string.Equals(p.Name, data.LastUsedPreset, StringComparison.OrdinalIgnoreCase));

        if (active is not null)
        {
            _settings.CopyFrom(active.ToSettings());
            _activePreset = active.Name;
        }
        else
        {
            _settings.CopyFrom(data.LastUsed ?? new ClockSettings());
            _activePreset = "";
        }

        ApplyAppearance();
        RefreshPresets();
        Tick();
    }

    // ══════════ 外观预览 ══════════

    private void ApplyAppearance()
    {
        try
        {
            var dark = ActualTheme == ElementTheme.Dark;
            var hasPhoto = !string.IsNullOrWhiteSpace(_settings.BackgroundImagePath);

            var face = new SolidColorBrush(ClockRender.FaceColor(_settings, dark, hasPhoto));
            TimeText.Foreground = face;
            SecText.Foreground = face;
            DateText.Foreground = face;

            Stage.Background = hasPhoto
                ? PhotoBrushOf(_settings.BackgroundImagePath, ClockRender.BaseBrush(_settings, dark))
                : ClockRender.BaseBrush(_settings, dark);

            VeilHost.Background = ClockRender.VeilBrush(_settings);

            var font = new FontFamily(ClockRender.NormalizeFont(_settings.FontFamily));
            TimeText.FontFamily = font;
            SecText.FontFamily = font;
            DateText.FontFamily = font;

            TimeText.FontSize = Math.Clamp(54 * _settings.Scale, 28, 72);
            SecText.FontSize = Math.Clamp(22 * _settings.Scale, 10, 30);
            DateText.FontSize = Math.Clamp(12 * _settings.Scale, 9, 18);
        }
        catch (Exception ex)
        {
            Log("浮窗外观渲染失败: " + ex.Message);
        }
    }

    private static Brush PhotoBrushOf(string path, Brush fallback)
    {
        try
        {
            var bmp = new BitmapImage { DecodePixelWidth = 480 };
            bmp.UriSource = new Uri(path);
            return new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
        }
        catch
        {
            return fallback;
        }
    }

    // ══════════ 预设列表 ══════════

    private void RefreshPresets()
    {
        _syncingPreset = true;
        try
        {
            PresetList.Items.Clear();
            ListViewItem? selected = null;

            if (_presets.Count == 0)
            {
                PresetList.Items.Add(new TextBlock
                {
                    Text = "尚未保存预设 · 可在「全屏时钟」工具页中保存",
                    FontSize = 12,
                    Foreground = Services.ThemeBrush.Get(this, "TextFillColorSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(4, 8, 4, 4),
                });
                return;
            }

            foreach (var preset in _presets)
            {
                var active = string.Equals(preset.Name, _activePreset, StringComparison.OrdinalIgnoreCase);
                var item = new ListViewItem
                {
                    Tag = preset,
                    Content = new TextBlock { Text = preset.Name, FontSize = 13 },
                };
                AutomationProperties.SetName(item, active
                    ? $"预设「{preset.Name}」（正在使用）"
                    : $"应用预设「{preset.Name}」");
                ToolTipService.SetToolTip(item, preset.Summary());
                PresetList.Items.Add(item);
                if (active) selected = item;
            }

            if (selected is not null) PresetList.SelectedItem = selected;
        }
        finally
        {
            _syncingPreset = false;
        }
    }

    private void PresetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPreset) return;
        if (PresetList.SelectedItem is not ListViewItem item || item.Tag is not ClockPreset preset) return;

        _settings.CopyFrom(preset.ToSettings());
        _activePreset = preset.Name;
        Persist();
        ApplyAppearance();
        Tick();
    }

    /// <summary>
    /// 恢复默认：退回出厂外观，并且**不再套用任何预设** ——
    /// 这条要一起写进存档，否则下次打开又被上次那套预设顶回去。
    /// </summary>
    private void ResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        _settings.CopyFrom(new ClockSettings());
        _activePreset = "";
        Persist();
        ApplyAppearance();
        RefreshPresets();
        Tick();
    }

    /// <summary>
    /// 落盘。⚠️ 先读回最新的一份再改：工具页那边也在写这个文件（它管 Presets 列表），
    /// 拿手上这份可能过期的快照整份覆盖，会把工具页刚存的预设抹掉。
    /// </summary>
    private void Persist()
    {
        var data = ClockPresetStore.Load();
        data.LastUsed = _settings.Clone();
        data.LastUsedPreset = _activePreset;
        ClockPresetStore.Save(data);
    }

    // ══════════ 时间 / 按钮 ══════════

    private long _lastUnit = -1;
    private void Tick(bool force = true)
    {
        var now = DateTime.Now;
        long unit = now.Ticks / (_settings.ShowSeconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute);
        if (!force && unit == _lastUnit) return;
        _lastUnit = unit;
        TimeText.Text = ClockRender.TimeText(now, _settings.Hour12);
        SecText.Text = ClockRender.SecText(now);
        DateText.Text = ClockRender.DateText(now);
        SecText.Visibility = _settings.ShowSeconds ? Visibility.Visible : Visibility.Collapsed;
        DateText.Visibility = _settings.ShowDate ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        var dark = ActualTheme == ElementTheme.Dark;
        Views.ClockFullscreenWindow.Show(_settings.Clone(), dark);

        // 打开全屏时浮窗自动关闭（收起），免得挡住全屏时钟中间那块字
        Views.ToolPaletteWindow.HidePalette();
    }

    private static void Log(string message)
    {
        try { Core.AppLog.Info("palette", message); }
        catch { /* 日志写不进去就算了，别反过来影响时钟 */ }
    }
}
