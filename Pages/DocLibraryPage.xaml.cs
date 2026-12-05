using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services.Docs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 电教指南库列表页（需求 15）。
///
/// <para>
/// 这一页只读**清单**（标题 / 作者 / 简介 / 标签），正文要等点开某篇时才用到 ——
/// 见 <see cref="DocLibrary"/> 的两层缓存说明。
/// </para>
/// <para>
/// 两个来源（2026-11-28）：ClassSoftwareHub 官方文档（桌面端仓库）与 CNEL 电教委员指南
/// （<see cref="CnelDocs"/>）。来源在搜索框右侧的下拉弹窗里切换，列表与搜索都只查当前来源。
/// </para>
/// <para>
/// CNEL 的正文按 0.12.2.1 这种编号书写，但接口给的 <c>chapter</c> 层级不齐（大章与小节混在同一个字段），
/// 所以左侧章节树在这里**按编号重建**：先归到顶层章（第零章…【EXTRA】第四章 / 附录 / 【Community】），
/// 再按 chapter 分小节，最后按标题里的编号做自然排序。详见 <see cref="BuildGroups"/>。
/// </para>
/// </summary>
public sealed partial class DocLibraryPage : Page
{
    private bool _syncing;
    private bool _buildingTree;
    private string _source = DocArticle.SourceCnel;

    /// <summary>当前浏览范围（"all"、某个章 / 小节节点）；从文章页回来时靠它恢复选中。</summary>
    private string _scopeKey = "all";
    private IReadOnlyList<DocArticle> _scope = Array.Empty<DocArticle>();

    /// <summary>上次建树时的清单指纹：清单没变就不再重建（保住展开状态与滚动位置）。</summary>
    private string _treeSignature = "";

    private readonly Dictionary<string, TreeViewNode> _nodes = new(StringComparer.Ordinal);

    public DocLibraryPage()
    {
        InitializeComponent();
        BuildSourceMenu();
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        DocLibrary.Changed -= OnDocsChanged;
        DocLibrary.Changed += OnDocsChanged;
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e) => DocLibrary.Changed -= OnDocsChanged;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        UpdateSourceChrome();
        Rebuild();
        _ = SyncAsync(force: false);

        // 首次进入电教指南库时顺带把 CNEL 缓存好（之后由 DocLibrary 的 3 天节流兜住）
        if (DocLibrary.Articles.All(a => !a.IsCnel))
            _ = DocLibrary.SyncCnelAsync();
    }

    // ── 来源切换 ────────────────────────────────────────────────

    private void BuildSourceMenu()
    {
        SourceOfficialItem.IsChecked = _source == DocArticle.SourceOfficial;
        SourceCnelItem.IsChecked = _source == DocArticle.SourceCnel;
    }

    private void SourceOfficial_Click(object sender, RoutedEventArgs e) =>
        SetSource(DocArticle.SourceOfficial);

    private void SourceCnel_Click(object sender, RoutedEventArgs e) =>
        SetSource(DocArticle.SourceCnel);

    private void SetSource(string source)
    {
        if (_source == source) return;

        _source = source;
        _scopeKey = "all";
        SetStatus("");
        UpdateSourceChrome();
        Rebuild();
        _ = SyncAsync(force: false);
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateSourceChrome()
    {
        var cnel = _source == DocArticle.SourceCnel;

        SubtitleText.Text = cnel
            ? "CNEL 电教委员指南：大屏与电脑维护的经验教程"
            : "电脑优化与使用技巧的图文教程";
        SourceButtonText.Text = cnel ? "CNEL 电教委员指南" : "官方文档";
        SubmitButton.Visibility = cnel ? Visibility.Collapsed : Visibility.Visible;

        // 官方文档没有章节，树整栏收起，把宽度全给卡片
        TreeColumn.Width = cnel ? new GridLength(300) : new GridLength(0);
        TreePane.Visibility = cnel ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── 同步 ────────────────────────────────────────────────────

    private async Task SyncAsync(bool force)
    {
        if (_syncing) return;
        _syncing = true;
        RefreshButton.IsEnabled = false;

        // 同步途中用户切了来源：结果不再往状态栏里写，免得张冠李戴
        var source = _source;

        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_source == source) SetStatus(message);
            });

            var result = source == DocArticle.SourceCnel
                ? await DocLibrary.SyncCnelAsync(force, progress)
                : await DocLibrary.SyncAsync(force, progress);

            if (_source == source)
            {
                SetStatus(result.Ok
                    ? $"{result.Message}　·　共 {CountOf(source)} 篇"
                    : result.Message);
                Rebuild();
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("docs", ex, "同步电教指南库");
            if (_source == source) SetStatus("电教指南库同步失败，正在显示本机已缓存的清单。");
        }
        finally
        {
            RefreshButton.IsEnabled = true;
            _syncing = false;
        }
    }

    /// <summary>后台（CNEL 预取）把清单补进本机时刷新树与卡片。</summary>
    private void OnDocsChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_syncing) return;
        Rebuild();
    });

    private int CountOf(string source) =>
        DocLibrary.Articles.Count(a => string.Equals(a.Source, source, StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<DocArticle> ArticlesOf(string source) =>
        DocLibrary.Articles
            .Where(a => string.Equals(a.Source, source, StringComparison.OrdinalIgnoreCase))
            .ToList();

    // ── 章节树 ──────────────────────────────────────────────────

    private void Rebuild()
    {
        // 清单没变就不重建：从文章页回来、或同步结果与预取重复时，保住展开状态与滚动位置
        var signature = _source + "|" + string.Join("|", ArticlesOf(_source)
            .Select(a => a.Id + ":" + a.Title + ":" + a.Chapter + ":" + a.Date));
        if (string.Equals(signature, _treeSignature, StringComparison.Ordinal))
        {
            ApplyFilter();
            return;
        }
        _treeSignature = signature;

        _nodes.Clear();
        _buildingTree = true;

        TreeViewNode? selected = null;
        try
        {
            ChapterTree.RootNodes.Clear();

            if (_source == DocArticle.SourceCnel)
            {
                var articles = ArticlesOf(DocArticle.SourceCnel);
                if (articles.Count > 0)
                {
                    var groups = BuildGroups(articles);
                    var ordered = groups.SelectMany(g => g.Articles).ToList();

                    var all = AddNode(ChapterTree.RootNodes, new DocNavItem
                    {
                        Key = "all",
                        Label = "全部文章",
                        Glyph = "\uE8FD",
                        Count = ordered.Count.ToString(),
                        Articles = ordered,
                    });

                    foreach (var group in groups)
                        AddNode(ChapterTree.RootNodes, group);

                    selected = _nodes.TryGetValue(_scopeKey, out var found) ? found : all;
                }
            }
        }
        finally
        {
            _buildingTree = false;
        }

        if (selected?.Content is DocNavItem item)
        {
            _scopeKey = item.Key;
            _scope = item.Articles;

            _buildingTree = true;
            ChapterTree.SelectedNode = selected;
            _buildingTree = false;

            for (var node = selected; node is not null; node = node.Parent)
                node.IsExpanded = true;
        }
        else
        {
            _scopeKey = "all";
            _scope = ArticlesOf(_source);

            _buildingTree = true;
            ChapterTree.SelectedNode = null;
            _buildingTree = false;
        }

        ApplyFilter();
    }

    private TreeViewNode AddNode(IList<TreeViewNode> target, DocNavItem item)
    {
        var node = new TreeViewNode { Content = item };
        _nodes[item.Key] = node;

        foreach (var child in item.Children)
            AddNode(node.Children, child);

        target.Add(node);
        return node;
    }

    private void ChapterTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (_buildingTree) return;
        if (sender.SelectedNode?.Content is not DocNavItem item)
            return;

        if (item.Article is DocArticle article)
        {
            App.MainWindow?.Shell.NavigateToDocArticle(article.Id);
            return;
        }

        _scopeKey = item.Key;
        _scope = item.Articles;
        if (sender.SelectedNode.Children.Count > 0) sender.SelectedNode.IsExpanded = true;
        ApplyFilter();
    }

    // ── 章节分组与排序（CNEL） ──────────────────────────────────

    private static readonly Regex ChapterNumber = new("^第([零一二三四五六七八九十]+)章", RegexOptions.Compiled);
    private static readonly Regex LeadingNumber = new(@"^\s*(\d+(?:\.\d+)*)", RegexOptions.Compiled);

    /// <summary>
    /// 接口的 chapter 字段层级不齐：有时是「第三章：…」，有时是「0.12.2 Office办公套件」。
    /// 这里先归到顶层章，再按原 chapter 分小节；同一层内按标题开头的编号自然排序，
    /// 让 0.9 排在 0.12 前面（字符串比较会把 0.12 排前面）。
    /// </summary>
    /// <summary>章 → 小节 → 文章的分组。文章页左侧列表也用它，保证两处顺序一致。</summary>
    internal static List<DocNavItem> BuildGroups(IReadOnlyList<DocArticle> articles)
    {
        // 顶层章名以数据里出现过的为准（「第一章：开始接手一台设备」这类带副标题的写法比默认名好看）
        var explicitNames = new Dictionary<int, string>();
        foreach (var article in articles)
        {
            var chapter = article.Chapter.Trim();
            if (chapter.Length == 0 || !IsTopLevelChapter(chapter)) continue;

            var rank = ChapterRank(chapter);
            if (rank >= 0 && !explicitNames.ContainsKey(rank)) explicitNames[rank] = chapter;
        }

        var groups = new List<(int Rank, string Title, List<DocArticle> Items)>();
        var index = new Dictionary<int, int>();
        foreach (var article in articles)
        {
            var (rank, title) = GroupOf(article, explicitNames);
            if (!index.TryGetValue(rank, out var at))
            {
                at = groups.Count;
                index[rank] = at;
                groups.Add((rank, title, new List<DocArticle>()));
            }
            groups[at].Items.Add(article);
        }

        var result = new List<DocNavItem>();
        foreach (var group in groups.OrderBy(g => g.Rank))
        {
            group.Items.Sort(CompareArticles);

            var node = new DocNavItem
            {
                Key = "g:" + group.Rank,
                Label = group.Title,
                Glyph = "\uE8B7",
                Count = group.Items.Count.ToString(),
                Articles = group.Items,
            };

            // 每一行要么是直挂的文章、要么是一个小节，按首篇的编号交错排
            var subgroups = new Dictionary<string, List<DocArticle>>(StringComparer.Ordinal);
            var rows = new List<(int[]? Sort, string Title, DocArticle? Leaf, List<DocArticle>? Items)>();

            foreach (var article in group.Items)
            {
                var chapter = article.Chapter.Trim();
                if (chapter.Length == 0 || string.Equals(chapter, group.Title, StringComparison.Ordinal))
                {
                    rows.Add((NumberKey(article.Title), article.Title, article, null));
                }
                else
                {
                    if (!subgroups.TryGetValue(chapter, out var list))
                    {
                        list = new List<DocArticle>();
                        subgroups[chapter] = list;
                    }
                    list.Add(article);
                }
            }

            foreach (var pair in subgroups)
            {
                var items = pair.Value;
                items.Sort(CompareArticles);
                rows.Add((NumberKey(items[0].Title), pair.Key, null, items));
            }

            rows.Sort((a, b) =>
            {
                var byNumber = CompareKeys(a.Sort, b.Sort);
                return byNumber != 0 ? byNumber : string.CompareOrdinal(a.Title, b.Title);
            });

            foreach (var row in rows)
            {
                if (row.Leaf is DocArticle leaf)
                {
                    node.Children.Add(LeafOf(leaf));
                    continue;
                }

                var section = new DocNavItem
                {
                    Key = "g:" + group.Rank + "/c:" + row.Title,
                    Label = row.Title,
                    Glyph = "\uE8B7",
                    Count = row.Items!.Count.ToString(),
                    Articles = row.Items,
                };
                foreach (var article in row.Items)
                    section.Children.Add(LeafOf(article));

                node.Children.Add(section);
            }

            result.Add(node);
        }

        return result;
    }

    private static DocNavItem LeafOf(DocArticle article) => new()
    {
        Key = "a:" + article.Id,
        Label = article.Title,
        Glyph = "\uE8A5",
        Article = article,
        Articles = new[] { article },
    };

    private static (int Rank, string Title) GroupOf(
        DocArticle article, IReadOnlyDictionary<int, string> explicitNames)
    {
        var chapter = article.Chapter.Trim();
        if (chapter.StartsWith("【Community】", StringComparison.Ordinal))
            return (200, "【Community】");

        var rank = ChapterRank(chapter);
        if (rank < 0) rank = ChapterRank(article.Title);
        if (rank < 0) return (100, "附录");

        return (rank, explicitNames.TryGetValue(rank, out var title) ? title : DefaultChapterName(rank));
    }

    private static bool IsTopLevelChapter(string chapter) =>
        ChapterNumber.IsMatch(chapter) || chapter.StartsWith("【EXTRA】", StringComparison.Ordinal);

    /// <summary>「第零章 / 【EXTRA】第四章 / 0.12.2 …」都折成一个章号；认不出来返回 -1。</summary>
    private static int ChapterRank(string text)
    {
        var value = (text ?? "").Trim();
        if (value.Length == 0) return -1;

        var match = ChapterNumber.Match(value);
        if (match.Success) return Numeral(match.Groups[1].Value);

        if (value.StartsWith("【EXTRA】", StringComparison.Ordinal)) return 4;

        match = LeadingNumber.Match(value);
        if (match.Success && int.TryParse(match.Groups[1].Value.Split('.')[0], out var number))
            return number;

        return -1;
    }

    private static int Numeral(string text)
    {
        var value = 0;
        foreach (var ch in text)
        {
            var digit = ch switch
            {
                '零' => 0, '一' => 1, '二' => 2, '三' => 3, '四' => 4,
                '五' => 5, '六' => 6, '七' => 7, '八' => 8, '九' => 9,
                '十' => 10,
                _ => -1,
            };
            if (digit < 0) continue;
            if (digit == 10) value = (value == 0 ? 1 : value) * 10;
            else value += digit;
        }
        return value;
    }

    private static string DefaultChapterName(int rank) => rank switch
    {
        0 => "第零章",
        1 => "第一章",
        2 => "第二章",
        3 => "第三章",
        4 => "第四章",
        5 => "第五章",
        6 => "第六章",
        7 => "第七章",
        8 => "第八章",
        9 => "第九章",
        10 => "第十章",
        _ => "第" + rank + "章",
    };

    private static int CompareArticles(DocArticle left, DocArticle right)
    {
        var byNumber = CompareKeys(NumberKey(left.Title), NumberKey(right.Title));
        return byNumber != 0 ? byNumber : string.CompareOrdinal(left.Title, right.Title);
    }

    private static int[]? NumberKey(string text)
    {
        var match = LeadingNumber.Match(text ?? "");
        if (!match.Success) return null;

        var parts = match.Groups[1].Value.Split('.');
        var values = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            values[i] = int.TryParse(parts[i], out var number) ? number : 0;
        return values;
    }

    private static int CompareKeys(int[]? left, int[]? right)
    {
        if (left is null || right is null)
            return left is null ? (right is null ? 0 : 1) : -1;

        var length = Math.Min(left.Length, right.Length);
        for (var i = 0; i < length; i++)
            if (left[i] != right[i]) return left[i].CompareTo(right[i]);

        return left.Length.CompareTo(right.Length);
    }

    // ── 卡片列表 ────────────────────────────────────────────────

    private void ApplyFilter()
    {
        var query = (SearchBox.Text ?? "").Trim();
        var scope = query.Length > 0 ? ArticlesOf(_source) : _scope;

        IReadOnlyList<DocArticle> rows = scope;
        if (query.Length > 0)
        {
            var parts = query
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToArray();

            rows = scope.Where(article => parts.All(part =>
                SearchText(article).Contains(part, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        CardGrid.ItemsSource = rows;
        UpdateCardWidth(CardGrid.ActualWidth);

        if (rows.Count == 0)
        {
            EmptyText.Text = query.Length > 0
                ? "没有找到匹配的文章。换个关键词试试。"
                : _source == DocArticle.SourceCnel
                    ? "CNEL 文档还没有同步到本机。检查网络后点刷新重试。"
                    : "电教指南库还没有文章。投稿通过后，教程会出现在这里。";
            EmptyPanel.Visibility = Visibility.Visible;
            CardGrid.Visibility = Visibility.Collapsed;
        }
        else
        {
            EmptyPanel.Visibility = Visibility.Collapsed;
            CardGrid.Visibility = Visibility.Visible;
        }
    }

    private static string SearchText(DocArticle article) =>
        article.Title + "\n" + article.Summary + "\n" + article.Author + "\n"
        + article.Chapter + "\n" + string.Join(" ", article.Tags);

    /// <summary>宽屏两列、窄屏一列；ItemWidth 按当前宽度分摊（含右侧 12 的卡片间距）。</summary>
    private void CardGrid_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateCardWidth(e.NewSize.Width);

    private void UpdateCardWidth(double width)
    {
        if (CardGrid.ItemsPanelRoot is not ItemsWrapGrid panel || width <= 0) return;

        var columns = width >= 700 ? 2 : 1;
        var itemWidth = Math.Floor(width / columns);
        if (Math.Abs(panel.ItemWidth - itemWidth) > 0.5)
            panel.ItemWidth = itemWidth;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = SyncAsync(force: true);

    private void Submit_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenExternal(DocLibrary.SubmitUrl());

    private void CardGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DocArticle article)
            App.MainWindow?.Shell.NavigateToDocArticle(article.Id);
    }

    private void Card_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is Border border) border.Opacity = 0.88;
    }

    private void Card_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is Border border) border.Opacity = 1.0;
    }
}

/// <summary>章节树上的一个节点（章 / 小节 / 文章）。</summary>
public sealed class DocNavItem
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Count { get; set; } = "";

    /// <summary>该节点覆盖的文章（点章 / 小节时卡片显示这些）。</summary>
    public IReadOnlyList<DocArticle> Articles { get; set; } = Array.Empty<DocArticle>();

    /// <summary>叶子节点对应的文章；章节点为 null。</summary>
    public DocArticle? Article { get; set; }

    public List<DocNavItem> Children { get; } = new();

    // TreeViewItem 的 UIA 名称取自 Content.ToString()，缺省会是类型全名
    public override string ToString() => Label;
}

/// <summary>
/// 章节树的行内容。节点模式下 ItemTemplate 收到的数据是 TreeViewNode 本身，
/// 绑定时经这里从它的 Content 里取字段。
/// </summary>
public static class DocTreeRow
{
    public static string Label(object content) => content is DocNavItem item ? item.Label : "";

    public static string Glyph(object content) => content is DocNavItem item ? item.Glyph : "";

    public static string Count(object content) => content is DocNavItem item ? item.Count : "";
}