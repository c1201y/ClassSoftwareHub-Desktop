using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Updating;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>发布说明里的一条（已经转过 Markdown，直接能往界面上摆）。</summary>
public sealed class NoteLine
{
    public NoteLine(string text, bool isBullet, bool isQuote = false, int orderNumber = 0)
    {
        Text = text;
        IsBullet = isBullet;
        IsQuote = isQuote;
        OrderNumber = orderNumber;
    }

    public string Text { get; }

    public bool IsBullet { get; }

    /// <summary>是不是 Markdown 的引用块（&gt; 段落）。</summary>
    public bool IsQuote { get; }

    /// <summary>有序列表序号（&gt;0 表示「1. xxx」这种）；0 表示无序列表或正文。</summary>
    public int OrderNumber { get; }

    /// <summary>行首标记：无序列表「•」、有序列表「1.」；引用与正文不留标记。</summary>
    public string Marker => OrderNumber > 0 ? $"{OrderNumber}." : (IsBullet ? "•" : "");

    /// <summary>有标记才留那一列宽度，正文段落与引用不留空档。</summary>
    public Visibility MarkerVisibility => (IsBullet || OrderNumber > 0) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>引用比条目淡一档，正文段落介于两者之间。</summary>
    public double Opacity => IsQuote ? 0.8 : (IsBullet || OrderNumber > 0 ? 0.95 : 0.85);

    /// <summary>引用块左侧竖线（3px）；非引用不留边。</summary>
    public Thickness QuoteBorderThickness => IsQuote ? new Thickness(3, 0, 0, 0) : new Thickness(0);

    /// <summary>引用块的左内边距，让正文与竖线之间有呼吸。</summary>
    public Thickness QuotePadding => IsQuote ? new Thickness(12, 2, 0, 2) : new Thickness(0);
}

/// <summary>
/// 发布说明里的一个**分组**：Markdown 的标题连同它下面的条目。
/// </summary>
public sealed class NoteBlock
{
    public NoteBlock(string title, IReadOnlyList<NoteLine> lines, Thickness margin)
    {
        Title = title;
        Lines = lines;
        Margin = margin;
    }

    public string Title { get; }

    public Visibility TitleVisibility => Title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public IReadOnlyList<NoteLine> Lines { get; }

    /// <summary>组间距（第一组不留上边距）。</summary>
    public Thickness Margin { get; }
}

/// <summary>更新日志里的一条发布。</summary>
public sealed class ReleaseRow
{
    public ReleaseRow(UpdateRelease release)
    {
        Tag = release.Tag;
        ChannelShort = release.Prerelease ? "预览" : "正式";
        DateShort = release.PublishedAt is null
            ? ""
            : release.PublishedAt.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        IsPrerelease = release.Prerelease;
        Blocks = ChangelogPage.ParseBlocks(release.Notes);
        WebUrl = $"https://github.com/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}/releases/tag/{Uri.EscapeDataString(release.Tag)}";

        // 副标题：日期 · 通道
        SubLine = DateShort.Length == 0 ? ChannelShort : $"{DateShort} · {ChannelShort}";
    }

    public string Tag { get; }

    /// <summary>左侧清单用的两字通道名（"预览" / "正式"）。</summary>
    public string ChannelShort { get; }

    /// <summary>左侧清单用的短日期（不带时间）。</summary>
    public string DateShort { get; }

    /// <summary>左侧清单的副标题："2026-10-17 · 预览"。</summary>
    public string SubLine { get; }

    /// <summary>该版本在 GitHub 上的发布页。</summary>
    public string WebUrl { get; }

    /// <summary>是不是预发布（「仅正式版」筛选靠它）。</summary>
    public bool IsPrerelease { get; }

    public IReadOnlyList<NoteBlock> Blocks { get; }
}

/// <summary>
/// 更新日志页（独立窗口「更新日志」里的内容）。
///
/// <para>
/// 内容来源 = 更新仓库的 Release 说明（跟「检查更新」同一份数据，不另维护一份文案）。
/// 左侧清单只负责选版本，右侧一次只显示选中的那一个版本；版本范围与检查更新收在
/// 左下角「设置」弹窗里（2026-12-24 参照 PowerToys「What's new」改版）。
/// </para>
/// </summary>
public sealed partial class ChangelogPage : Page
{
    private const int MaxReleases = 30;

    private readonly UpdateService _updater = UpdateService.CreateDefault();
    private bool _busy;

    /// <summary>仓库拉回来的**全部**发布（不过滤），筛选和左侧清单都在它上面做。</summary>
    private List<ReleaseRow> _all = new();

    /// <summary>当前筛出来的那批，左侧导航绑的是它。</summary>
    private List<ReleaseRow> _rows = new();

    /// <summary>左侧当前选中的那条（右侧只显示它）。</summary>
    private ReleaseRow? _selected;

    /// <summary>程序化同步 NavigationView.SelectedItem 时抑制 SelectionChanged（防循环）。</summary>
    private bool _syncingSelection;

    /// <summary>版本范围：false = 全部版本（默认），true = 仅正式版。</summary>
    private bool _stableOnly;

    public ChangelogPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;

        LoadingPanel.Visibility = Visibility.Visible;
        FallbackPanel.Visibility = Visibility.Collapsed;
        ReleaseList.ItemsSource = null;
        FetchNote.Visibility = Visibility.Collapsed;
        _selected = null;
        _syncingSelection = true;
        try
        {
            NavView.SelectedItem = null;
            NavView.MenuItemsSource = null;
        }
        finally { _syncingSelection = false; }

        try
        {
            if (!_updater.Source.IsConfigured)
            {
                ShowFallback("尚未配置更新仓库地址，无法显示发布说明。");
                return;
            }

            // ⚠️ 故意用 Insider 通道去拉（它是"两种都收"的 permissive 那一档），
            //    这样「全部版本」在正式版通道的用户那儿也看得到完整历史 ——
            //    筛选交给弹窗里的版本范围，不再跟着用户的更新通道走。
            var releases = await _updater.GetHistoryAsync(UpdateChannel.Insider, MaxReleases);

            if (releases.Count == 0)
            {
                ShowFallback("更新仓库尚未发布任何版本。发布后，各版本的更新说明将显示在此处。");
                return;
            }

            _all = releases.Select(r => new ReleaseRow(r)).ToList();
            ApplyFilter(scrollToTop: true);
        }
        catch (Exception ex)
        {
            ShowFallback($"无法读取发布说明（{ex.GetType().Name}）。可能为无网络连接，或 GitHub 暂时不可访问：请单击左下角「设置」里的「检查更新」重试。");
        }
        finally
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            _busy = false;
        }
    }

    /// <summary>按版本范围筛一遍并同步左侧清单；右侧显示筛出来的第一条。</summary>
    private void ApplyFilter(bool scrollToTop)
    {
        _rows = _stableOnly ? _all.Where(r => !r.IsPrerelease).ToList() : new List<ReleaseRow>(_all);

        _syncingSelection = true;
        try { NavView.MenuItemsSource = _rows; }
        finally { _syncingSelection = false; }

        if (_rows.Count == 0)
        {
            ReleaseList.ItemsSource = null;
            FetchNote.Visibility = Visibility.Collapsed;
            ShowFallback(_stableOnly
                ? "当前范围内没有正式版发布。切换至「全部版本」可查看预览版本记录。"
                : "更新仓库尚未发布任何版本。发布后，各版本的更新说明将显示在此处。");
            return;
        }

        FallbackPanel.Visibility = Visibility.Collapsed;
        FetchNoteText.Text = $"当前获取 {_all.Count} 个过往版本记录，更多记录请查看 GitHub Release";
        FetchNote.Visibility = Visibility.Visible;

        SelectRow(_rows[0], scroll: scrollToTop);
    }

    /// <summary>选中某一条：同步左侧高亮，右侧只显示这一条并回到顶部。</summary>
    private void SelectRow(ReleaseRow row, bool scroll)
    {
        _selected = row;

        _syncingSelection = true;
        try
        {
            if (!ReferenceEquals(NavView.SelectedItem, row)) NavView.SelectedItem = row;
        }
        finally
        {
            _syncingSelection = false;
        }

        // 每个版本单独一页：右侧一次只摆这一版，不把全部版本首尾相连
        ReleaseList.ItemsSource = new[] { row };

        if (scroll) ReleaseScroll.ChangeView(null, 0, null);
    }

    // ══════════════════════════════════════════════════════════════
    //  标准 NavigationView：左栏版本清单 + 左下角内置「设置」
    // ══════════════════════════════════════════════════════════════

    private void NavView_Loaded(object sender, RoutedEventArgs e)
    {
        // 内置设置项的文案固定为中文「设置」
        try
        {
            if (NavView.SettingsItem is NavigationViewItem settings) settings.Content = "设置";
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "设置导航项文案失败：" + ex.Message);
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingSelection || args.IsSettingsSelected) return;
        if (args.SelectedItem is ReleaseRow row) SelectRow(row, scroll: true);
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (!args.IsSettingsInvoked) return;

        // 点内置「设置」后 NavigationView 会把选中项切到设置项：立刻把高亮还给当前版本
        RestoreSelection();

        // 版本与更新独立成窗；版本范围变更是即时回调（左侧清单跟着筛）
        Views.VersionSettingsWindow.Show(_all, _stableOnly, OnRangeChangedFromWindow);
    }

    private void RestoreSelection()
    {
        _syncingSelection = true;
        try
        {
            if (_selected is not null) NavView.SelectedItem = _selected;
        }
        finally { _syncingSelection = false; }
    }

    private void OnRangeChangedFromWindow(bool stableOnly)
    {
        if (stableOnly == _stableOnly) return;
        _stableOnly = stableOnly;
        if (_all.Count > 0) ApplyFilter(scrollToTop: true);
    }

    /// <summary>
    /// 窗体过窄时 NavigationView 自己会把左栏收起成汉堡按钮（PaneDisplayMode=Auto）；
    /// 此时内容区顶部让出 48 给悬浮的展开按钮，免得压在版本标题上。
    /// </summary>
    private void NavView_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        ContentHost.Margin = sender.DisplayMode == NavigationViewDisplayMode.Expanded
            ? new Thickness(0)
            : new Thickness(0, 48, 0, 0);
    }

    private void ShowFallback(string message)
    {
        FallbackText.Text = message;
        FallbackPanel.Visibility = Visibility.Visible;
    }

    private void OpenWeb_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenExternal($"https://github.com/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}/releases");

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url } && url.Length > 0)
            App.MainWindow?.OpenExternal(url);
    }

    // ══════════════════════════════════════════════════════════════
    //  发布说明是 Markdown。这里只做**轻量**处理，不做完整渲染：
    //  GitHub Release 正文基本就是「若干标题 + 一串 * 列表」，把标题当分组边界、
    //  认出列表项、去掉行内标记，读起来就顺了。真上 Markdown 渲染器不划算。
    // ══════════════════════════════════════════════════════════════

    internal static IReadOnlyList<NoteBlock> ParseBlocks(string? markdown)
    {
        var blocks = new List<NoteBlock>();
        if (string.IsNullOrWhiteSpace(markdown)) return blocks;

        var lines = new List<NoteLine>();
        var title = "";

        void Flush()
        {
            if (lines.Count == 0 && title.Length == 0) return;

            // 组间距：第一组贴顶，后面每组留 16
            blocks.Add(new NoteBlock(title, lines.ToList(), blocks.Count == 0
                ? new Thickness(0)
                : new Thickness(0, 16, 0, 0)));

            lines.Clear();
            title = "";
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            // Markdown 的 setext 标题下划线（一整行 --- 或 ===）：不是内容
            if (line.All(c => c is '-' or '=')) continue;

            // 图片行（![alt](url)）：应用里没必要显示
            if (line.StartsWith("![")) continue;

            if (line.StartsWith('#'))
            {
                var heading = Inline(line.TrimStart('#').Trim());
                if (heading.Length == 0) continue;

                Flush();          // 上一组到此为止，新的标题开启下一组
                title = heading;
                continue;
            }

            // 引用块「> …」：剥掉 > 与多余空格，按引用行渲染（左侧竖线 + 淡一档）
            if (line.StartsWith('>'))
            {
                var quoted = Inline(line.TrimStart('>').Trim());
                if (quoted.Length > 0) lines.Add(new NoteLine(quoted, isBullet: false, isQuote: true));
                continue;
            }

            // 有序列表「1. / 1) / 1、」：保留序号，用「1.」代替圆点
            var ordered = Regex.Match(line, @"^(\d{1,3})[.)、]\s+(.+)$");
            if (ordered.Success)
            {
                var text = Inline(ordered.Groups[2].Value.Trim());
                if (text.Length > 0)
                    lines.Add(new NoteLine(text, isBullet: false, orderNumber: int.Parse(ordered.Groups[1].Value)));
                continue;
            }

            if (line.StartsWith("* ") || line.StartsWith("- ") || line.StartsWith("+ "))
            {
                var text = Inline(line[2..].Trim());
                if (text.Length > 0) lines.Add(new NoteLine(text, isBullet: true));
                continue;
            }

            lines.Add(new NoteLine(Inline(line), isBullet: false));
        }

        Flush();
        return blocks;
    }

    /// <summary>去掉行内标记：[文字](链接)→文字，**粗体**→粗体，`代码`→代码，顺手删掉「（作者@xxx）」。</summary>
    private static string Inline(string s)
    {
        s = Regex.Replace(s, @"（作者\s*\[?@?[^）]*）", "");
        s = Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        return s.Trim();
    }
}
