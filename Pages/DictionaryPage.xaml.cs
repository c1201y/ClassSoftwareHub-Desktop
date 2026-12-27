using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core.Dictionary;
using ClassSoftwareHub.Desktop.Services.Dictionary;
using ClassSoftwareHub.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>收藏夹 TreeView 的节点内容。</summary>
public sealed class FavNodeData
{
    public string Kind { get; init; } = "folder";   // folder / word
    public string Id { get; init; } = "";
    public string FolderId { get; init; } = "";     // word 节点所属收藏夹
    public string Label { get; init; } = "";
    public string DateLabel { get; init; } = "";
    public string CountLabel { get; init; } = "";
    public string Word { get; init; } = "";
    public override string ToString() => Label;
}

/// <summary>TreeView 节点模式下，模板经这里从 Content 取字段。</summary>
public static class FavTreeRow
{
    public static string Label(object content) => content is FavNodeData d ? d.Label : "";
    public static string Date(object content) => content is FavNodeData d ? d.DateLabel : "";
    public static string Count(object content) => content is FavNodeData d ? d.CountLabel : "";
    public static string Glyph(object content) => content is FavNodeData d
        ? (d.Kind == "folder" ? "\uE8B7" : "\uE8F1")
        : "";
}

/// <summary>
/// 查阅单词（2026-12-27 重排，功能沿用 DictionaryService）：
/// 左栏单输入自动判断查词 / 中文词语候选 / 整句翻译，右栏词典源优先级 + 历史入口 + 收藏夹树。
/// 页面只负责「把请求送出去、把结果摆出来」，词源与排序由服务层决定。
/// </summary>
public sealed partial class DictionaryPage : Page
{
    private const int HistoryLimit = 10;
    private const int SuggestLimit = 8;

    private bool _wordBusy;
    private bool _loadingSource;
    private int _suggestToken;
    private DictEntry? _lastEntry;
    private string _selectedFolderId = DictionaryFavoritesRoot.DefaultId;
    private FavNodeData? _selectedNodeData;

    private Style SecondaryTextStyle => (Style)Resources["DictSecondaryTextStyle"];

    public DictionaryPage()
    {
        InitializeComponent();
        var settings = App.Settings.Current;
        settings.DictionaryHistoryAt ??= new List<string>();
        settings.DictionaryFavorites ??= new DictionaryFavoritesRoot();
        settings.DictionaryFavorites.EnsureDefault();

        DictSourceCombo.SelectedIndex = Core.Dictionary.DictSourceModes.Normalize(settings.DictionarySource) switch
        {
            Core.Dictionary.DictSourceModes.OnlineFirst => 1,
            Core.Dictionary.DictSourceModes.OfflineOnly => 2,
            Core.Dictionary.DictSourceModes.OnlineOnly => 3,
            _ => 0,
        };
        _loadingSource = false;

        RenderHistoryCount();
        RenderFavorites();

        ApplySplit();
        BodyHost.SizeChanged += (_, _) => ApplySplit();
        PageScroll.SizeChanged += (_, _) => ApplySplit();

        Loaded += (_, _) => WordBox.Focus(FocusState.Programmatic);
    }

    /// <summary>宽窗左 3/5 查询（长词条栏内自滚）、右 2/5 设置 + 历史 + 收藏；窄窗自动单列。</summary>
    private void ApplySplit()
    {
        Core.ResponsiveSplit.Apply(
            BodyHost, SplitGrid, DisplayHost, RightScroll,
            DisplayRow, SettingsRow, DisplayCol, SettingsCol,
            wideSettingsMinWidth: 360, wideSplitMinHeight: 460);

        var narrow = BodyHost.ActualWidth > 0 && BodyHost.ActualWidth < Core.ResponsiveSplit.SingleColumnBelow;
        WordResultScroll.MaxHeight = narrow ? 560 : double.PositiveInfinity;
        WordResultScroll.MinHeight = narrow ? 240 : 0;

        OuterGrid.MinHeight = narrow || PageScroll.ViewportHeight <= 0
            ? 0
            : Math.Max(0, PageScroll.ViewportHeight - 80);
    }

    // ═══════════════════════ 一、单输入查询 ═══════════════════════

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectedIndex="0" 在 InitializeComponent 期间就会触发本事件，此时 WordBox 尚未赋值
        if (WordBox is null) return;

        // 切换类型后更新输入框提示，方便知道当前按什么查
        WordBox.PlaceholderText = ModeCombo.SelectedIndex switch
        {
            1 => "输入英文单词",
            2 => "输入英文词组，例如 in the long run",
            3 => "输入中文词语，查看相近英文词语",
            4 => "输入中文句子，整句翻译",
            5 => "输入英文句子，整句翻译",
            _ => "输入单词、词组、中文词语或句子",
        };
    }

    private async void WordBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (ModeCombo.SelectedIndex is 3 or 4 or 5)
        {
            sender.ItemsSource = null;
            return;
        }

        var text = sender.Text ?? "";
        var token = ++_suggestToken;

        // 中文不打补全：词库只存英文词，拿中文当前缀一个候选都出不来
        if (LexiconFormat.HasChinese(text) || text.Trim().Length == 0)
        {
            sender.ItemsSource = null;
            return;
        }

        await LocalLexicon.EnsureLoadedAsync();
        if (token != _suggestToken) return;

        var list = LocalLexicon.Suggest(text, SuggestLimit);
        sender.ItemsSource = list.Count > 0 ? list : null;
    }

    private void WordBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        // 提交后立刻收起候选列表，不然下拉会一直盖在结果上面
        sender.ItemsSource = null;
        sender.IsSuggestionListOpen = false;
        SubmitQuery(args.ChosenSuggestion as string ?? args.QueryText);
    }

    /// <summary>按输入类型分派：自动判断 / 单词 / 词组 / 中文词语 / 中文句子 / 英文句子。</summary>
    private void SubmitQuery(string? query)
    {
        var text = (query ?? "").Trim();
        if (text.Length == 0) return;

        switch (ModeCombo.SelectedIndex)
        {
            case 1:
            case 2:
                _ = SearchWordAsync(text, QueryModes.Word);
                break;
            case 3:
                _ = LookupChineseWordsAsync(text);
                break;
            case 4:
            case 5:
                _ = TranslateAsync(text);
                break;
            default:
                if (LexiconFormat.HasChinese(text) && !QueryModes.LooksLikeSentence(text))
                    _ = LookupChineseWordsAsync(text);
                else
                    _ = SearchWordAsync(text, QueryModes.Auto);
                break;
        }
    }

    private async Task SearchWordAsync(string? query, string mode = QueryModes.Word)
    {
        if (_wordBusy) return;

        var text = (query ?? "").Trim();
        if (text.Length == 0) return;

        if (!string.Equals(WordBox.Text, text, StringComparison.Ordinal)) WordBox.Text = text;

        _wordBusy = true;
        WordNotice.IsOpen = false;

        try
        {
            var result = await DictionaryService.LookupAsync(text, mode);

            if (result.Found)
            {
                if (result.Entry!.IsZhToEn)
                    RenderChineseCandidates(result.Entry);
                else
                    RenderEntry(result.Entry);

                Remember(text);
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                _lastEntry = null;
                WordResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("dict", ex, "查询单词");
            ShowNote(WordNotice, "查询时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    /// <summary>输入中文词语：给出相近意思的英文词语，点一下直接查它的释义。</summary>
    private async Task LookupChineseWordsAsync(string text)
    {
        if (_wordBusy) return;
        _wordBusy = true;
        WordNotice.IsOpen = false;

        try
        {
            var result = await DictionaryService.LookupAsync(text, QueryModes.Word);
            if (result.Entry is { IsZhToEn: true, Senses.Count: > 0 })
            {
                RenderChineseCandidates(result.Entry);
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Informational);
            }
            else if (result.Translation is { IsEmpty: false })
            {
                RenderTranslation(result.Translation);
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                _lastEntry = null;
                WordResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("dict", ex, "查询中文词语");
            ShowNote(WordNotice, "查询时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    private void RenderChineseCandidates(DictEntry entry)
    {
        _lastEntry = null;
        ChineseCandidatePanel.Children.Clear();

        foreach (var sense in entry.Senses)
        {
            var link = new HyperlinkButton
            {
                Content = sense.Text,
                FontSize = 18,
                Padding = new Thickness(0, 3, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            var word = sense.Text;
            link.Click += (_, _) => _ = SearchWordAsync(word, QueryModes.Word);
            ChineseCandidatePanel.Children.Add(link);
        }

        WordBlock.Visibility = Visibility.Collapsed;
        TransBlock.Visibility = Visibility.Collapsed;
        ChineseCandidates.Visibility = Visibility.Visible;
        WordResultScroll.Visibility = Visibility.Visible;
        WordResultScroll.ChangeView(0, 0, null);
    }

    private void RenderEntry(DictEntry entry)
    {
        _lastEntry = entry;

        WordText.Text = entry.Word;
        WordSource.Text = entry.SourceLabel;
        PhoneticText.Text = entry.Phonetic;
        PhoneticText.Visibility = entry.Phonetic.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SpeakButton.Visibility = entry.IsZhToEn ? Visibility.Collapsed : Visibility.Visible;

        var favorited = App.Settings.Current.DictionaryFavorites.Contains(entry.Word);
        FavToggle.IsChecked = favorited;
        FavToggle.Content = favorited ? "已收藏" : "收藏";

        SensePanel.Children.Clear();
        for (var i = 0; i < entry.Senses.Count; i++)
        {
            if (i > 0 && !entry.IsZhToEn) SensePanel.Children.Add(Separator());
            SensePanel.Children.Add(BuildSense(entry.Senses[i], entry.IsZhToEn));
        }

        ExamplePanel.Children.Clear();
        foreach (var example in entry.Examples) ExamplePanel.Children.Add(BuildExample(example));
        ExampleBlock.Visibility = entry.Examples.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        RenderForms(entry);
        RenderDerivatives(entry);
        RenderPhrases(entry);

        ChineseCandidates.Visibility = Visibility.Collapsed;
        TransBlock.Visibility = Visibility.Collapsed;
        WordBlock.Visibility = Visibility.Visible;
        WordResultScroll.Visibility = Visibility.Visible;
        WordResultScroll.ChangeView(0, 0, null);   // 切词时回到顶部
    }

    /// <summary>词形变化：一行一个「名称 → 写法」，写法可点复制。</summary>
    private void RenderForms(DictEntry entry)
    {
        FormsPanel.Children.Clear();

        foreach (var form in entry.Forms)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

            row.Children.Add(new TextBlock
            {
                Text = form.Name,
                FontSize = 14,
                Style = SecondaryTextStyle,
                MinWidth = 100,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var link = new HyperlinkButton
            {
                Content = form.Value,
                FontSize = 16,
                Padding = new Thickness(0),
            };
            link.Click += (_, _) => CopyText(form.Value, WordNotice, "已复制「" + form.Value + "」。");
            row.Children.Add(link);

            FormsPanel.Children.Add(row);
        }

        FormsBlock.Visibility = entry.Forms.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>派生词：词性标签 + 单词（可点查询）+ 中文意思。</summary>
    private void RenderDerivatives(DictEntry entry)
    {
        DerivativePanel.Children.Clear();

        foreach (var item in entry.Derivatives)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (item.Pos.Length > 0)
            {
                var pos = new TextBlock
                {
                    Text = item.Pos,
                    FontSize = 14,
                    Style = SecondaryTextStyle,
                    MinWidth = 48,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(pos, 0);
                row.Children.Add(pos);
            }

            // 点派生词直接查它 —— 派生词正是学生的下一个疑问点，省一次手输
            var word = new HyperlinkButton
            {
                Content = item.Word,
                FontSize = 16,
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            word.Click += (_, _) => _ = SearchWordAsync(item.Word, QueryModes.Word);
            Grid.SetColumn(word, 1);
            row.Children.Add(word);

            if (item.Meaning.Length > 0)
            {
                var meaning = new TextBlock
                {
                    Text = item.Meaning,
                    FontSize = 14,
                    Style = SecondaryTextStyle,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(meaning, 2);
                row.Children.Add(meaning);
            }

            DerivativePanel.Children.Add(row);
        }

        DerivativeBlock.Visibility = entry.Derivatives.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>短语搭配：英文短语 + 中文意思。</summary>
    private void RenderPhrases(DictEntry entry)
    {
        PhrasePanel.Children.Clear();

        foreach (var phrase in entry.Phrases)
        {
            var stack = new StackPanel { Spacing = 3 };
            stack.Children.Add(new TextBlock
            {
                Text = phrase.En,
                FontSize = 16,
                IsTextSelectionEnabled = true,
            });
            stack.Children.Add(new TextBlock
            {
                Text = phrase.Zh,
                FontSize = 14,
                Style = SecondaryTextStyle,
                TextWrapping = TextWrapping.Wrap,
            });
            PhrasePanel.Children.Add(stack);
        }

        PhraseBlock.Visibility = entry.Phrases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement BuildSense(DictSense sense, bool zhToEn)
    {
        if (zhToEn)
        {
            var link = new HyperlinkButton
            {
                Content = sense.Text,
                FontSize = 17,
                Padding = new Thickness(0, 1, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            link.Click += (_, _) => CopyText(sense.Text, WordNotice, "已复制「" + sense.Text + "」。");
            return link;
        }

        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (sense.Pos.Length > 0)
        {
            var pos = new TextBlock
            {
                Text = sense.Pos,
                FontSize = 16,
                Style = SecondaryTextStyle,
                MinWidth = 48,
                Margin = new Thickness(0, 4, 0, 0)
            };
            Grid.SetColumn(pos, 0);
            row.Children.Add(pos);
        }

        var textBlock = BuildSenseText(sense.Text);
        Grid.SetColumn(textBlock, sense.Pos.Length > 0 ? 1 : 0);
        Grid.SetColumnSpan(textBlock, sense.Pos.Length > 0 ? 1 : 2);
        row.Children.Add(textBlock);

        return row;
    }

    /// <summary>
    /// 一个义项文字太长（「do」的动词义有几十层意思）时按分号拆成编号分点，避免挤成一整坨。
    /// 只有一条时仍是一段普通文字。
    /// </summary>
    private FrameworkElement BuildSenseText(string text)
    {
        var parts = text.Split(new[] { '；', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length <= 1)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 16,
                LineHeight = 26,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            };
        }

        var panel = new StackPanel { Spacing = 4 };
        for (var i = 0; i < parts.Length; i++)
        {
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var number = new TextBlock
            {
                Text = (i + 1) + ".",
                FontSize = 15,
                Style = SecondaryTextStyle,
                MinWidth = 24,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0),
            };
            Grid.SetColumn(number, 0);
            line.Children.Add(number);

            var body = new TextBlock
            {
                Text = parts[i],
                FontSize = 16,
                LineHeight = 25,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            Grid.SetColumn(body, 1);
            line.Children.Add(body);

            panel.Children.Add(line);
        }

        return panel;
    }

    private UIElement BuildExample(DictExample example)
    {
        var stack = new StackPanel { Spacing = 3 };

        stack.Children.Add(new TextBlock
        {
            Text = example.En,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });

        if (example.Zh.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = example.Zh,
                FontSize = 14,
                Style = SecondaryTextStyle,
                TextWrapping = TextWrapping.Wrap
            });
        }

        return stack;
    }

    private UIElement Separator() => new Border { Style = (Style)Resources["DictDividerStyle"] };

    private void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (_lastEntry is null) return;
        Pronunciation.Play(_lastEntry.Word);
    }

    private void CopyWord_Click(object sender, RoutedEventArgs e)
        => CopyText(BuildCopyText(_lastEntry), WordNotice, "已复制到剪贴板。");

    /// <summary>拼成能直接粘进教案的纯文本：词 + 音标 + 逐条释义 + 词形/派生/短语 + 例句。</summary>
    private static string BuildCopyText(DictEntry? entry)
    {
        if (entry is null) return "";

        var sb = new StringBuilder();
        sb.Append(entry.Word);
        if (entry.Phonetic.Length > 0) sb.Append(' ').Append(entry.Phonetic);
        sb.AppendLine();

        foreach (var sense in entry.Senses)
        {
            if (sense.Pos.Length > 0) sb.Append(sense.Pos).Append(' ');
            sb.AppendLine(sense.Text);
        }

        if (entry.Forms.Count > 0)
        {
            sb.AppendLine();
            foreach (var f in entry.Forms) sb.AppendLine(f.Name + "：" + f.Value);
        }

        if (entry.Derivatives.Count > 0)
        {
            sb.AppendLine().AppendLine("派生词");
            foreach (var d in entry.Derivatives)
            {
                if (d.Pos.Length > 0) sb.Append(d.Pos).Append(' ');
                sb.Append(d.Word);
                if (d.Meaning.Length > 0) sb.Append(' ').Append(d.Meaning);
                sb.AppendLine();
            }
        }

        if (entry.Phrases.Count > 0)
        {
            sb.AppendLine().AppendLine("短语");
            foreach (var p in entry.Phrases) sb.AppendLine(p.En + "  " + p.Zh);
        }

        foreach (var example in entry.Examples)
        {
            sb.AppendLine().AppendLine(example.En);
            if (example.Zh.Length > 0) sb.AppendLine(example.Zh);
        }

        return sb.ToString().TrimEnd();
    }

    // ═══════════════════════ 二、整句翻译 ═══════════════════════

    private async Task TranslateAsync(string text)
    {
        if (_wordBusy) return;
        if (text.Length == 0)
        {
            ShowNote(WordNotice, "请先输入要翻译的句子。", InfoBarSeverity.Informational);
            return;
        }

        _wordBusy = true;
        WordNotice.IsOpen = false;
        try
        {
            var result = await DictionaryService.LookupAsync(text, QueryModes.Sentence);
            if (result.Translation is { IsEmpty: false })
            {
                RenderTranslation(result.Translation);
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                WordResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(WordNotice, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("dict", ex, "翻译句子");
            ShowNote(WordNotice, "翻译时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    private void RenderTranslation(TranslationResult translation)
    {
        TransDirection.Text = translation.DirectionLabel;
        TransProvider.Text = translation.Provider;
        TransTarget.Text = translation.Target;
        TransSource.Text = translation.Source;

        WordBlock.Visibility = Visibility.Collapsed;
        ChineseCandidates.Visibility = Visibility.Collapsed;
        TransBlock.Visibility = Visibility.Visible;
        WordResultScroll.Visibility = Visibility.Visible;
        WordResultScroll.ChangeView(0, 0, null);
    }

    private void CopyTranslation_Click(object sender, RoutedEventArgs e)
        => CopyText(TransTarget.Text, WordNotice, "已复制译文。");

    // ═══════════════════════ 三、词典源优先级 ═══════════════════════

    private void DictSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSource) return;
        if (DictSourceCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string mode) return;

        App.Settings.Current.DictionarySource = Core.Dictionary.DictSourceModes.Normalize(mode);
        App.Settings.Save();
    }

    // ═══════════════════════ 四、收藏夹 ═══════════════════════

    private DictionaryFavoritesRoot Fav => App.Settings.Current.DictionaryFavorites;

    /// <summary>收藏按钮：弹出收藏夹选择（一级 + 二级），选哪个夹就收藏/移动到哪个夹。</summary>
    private void FavToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_lastEntry is null)
        {
            FavToggle.IsChecked = false;
            return;
        }

        ShowFolderPicker(FavToggle, _lastEntry.Word);
    }

    private void SyncFavToggle()
    {
        if (_lastEntry is null) return;
        var fav = Fav.Contains(_lastEntry.Word);
        FavToggle.IsChecked = fav;
        FavToggle.Content = fav ? "已收藏" : "收藏";
    }

    private void ShowFolderPicker(FrameworkElement anchor, string word)
    {
        var already = Fav.Contains(word);
        var panel = new StackPanel { MinWidth = 230, Spacing = 2 };
        var currentFolderId = Fav.AllWords()
            .FirstOrDefault(x => string.Equals(x.Word.Word, word, StringComparison.OrdinalIgnoreCase))
            .Folder?.Id;

        void AddFolder(FavoriteFolder folder, int indent)
        {
            var isCurrent = folder.Id == currentFolderId;
            var btn = new Button
            {
                Content = (isCurrent ? "✓ " : "") + folder.Name,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(indent, 0, 0, 0),
                FontSize = 14,
                Padding = new Thickness(10, 5, 10, 5),
            };
            btn.Click += (_, _) =>
            {
                Fav.Move(word, folder.Id);
                _selectedFolderId = folder.Id;
            };
            panel.Children.Add(btn);
        }

        foreach (var folder in Fav.Folders)
        {
            AddFolder(folder, 0);
            foreach (var child in folder.Children) AddFolder(child, 22);
        }

        panel.Children.Add(new Border { Style = (Style)Resources["DictDividerStyle"], Margin = new Thickness(0, 4, 0, 4) });

        var newBtn = new Button
        {
            Content = "新建收藏夹…",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            FontSize = 14,
            Padding = new Thickness(10, 5, 10, 5),
        };
        newBtn.Click += async (_, _) =>
        {
            var name = await AskFolderNameAsync("新建收藏夹", "新建后直接收藏到该收藏夹。");
            if (name is null) return;
            var folder = Fav.AddFolder(name);
            if (folder is null) return;
            Fav.Move(word, folder.Id);
            _selectedFolderId = folder.Id;
        };
        panel.Children.Add(newBtn);

        if (already)
        {
            var removeBtn = new Button
            {
                Content = "取消收藏",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                FontSize = 14,
                Padding = new Thickness(10, 5, 10, 5),
            };
            removeBtn.Click += (_, _) => Fav.Remove(word);
            panel.Children.Add(removeBtn);
        }

        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        flyout.Closed += (_, _) =>
        {
            App.Settings.Save();
            RenderFavorites();
            SyncFavToggle();
        };
        flyout.ShowAt(anchor);
    }

    private void FavAddCurrent_Click(object sender, RoutedEventArgs e)
    {
        var word = _lastEntry?.Word ?? (WordBox.Text ?? "").Trim();
        if (word.Length == 0)
        {
            ShowNote(WordNotice, "请先查询一个单词再收藏。", InfoBarSeverity.Informational);
            return;
        }

        Fav.Add(word, _selectedFolderId);
        App.Settings.Save();
        SyncFavToggle();
        RenderFavorites();
    }

    private void FavSearchToggle_Click(object sender, RoutedEventArgs e)
    {
        var show = FavSearchToggle.IsChecked == true;
        FavSearchBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            FavSearchBox.Focus(FocusState.Programmatic);
        }
        else
        {
            FavSearchBox.Text = "";
            RenderFavorites();
        }
    }

    private void FavSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        => RenderFavorites();

    private static TreeViewNode FolderNode(FavoriteFolder folder, int count, out FavNodeData data)
    {
        data = new FavNodeData
        {
            Kind = "folder",
            Id = folder.Id,
            Label = folder.Name,
            CountLabel = count > 0 ? $"({count})" : "",
        };
        return new TreeViewNode { Content = data, IsExpanded = true };
    }

    private static TreeViewNode WordNode(FavoriteFolder folder, FavoriteWord word)
        => new()
        {
            Content = new FavNodeData
            {
                Kind = "word",
                Id = folder.Id,
                FolderId = folder.Id,
                Label = word.Word,
                Word = word.Word,
                DateLabel = word.AddedAt.ToString("yyyy-MM-dd"),
            },
        };

    private void RenderFavorites()
    {
        var filter = (FavSearchBox.Text ?? "").Trim();
        var hasFilter = filter.Length > 0;
        Fav.EnsureDefault();

        FavoriteTree.RootNodes.Clear();
        FavNodeData? selectedFolderData = null;

        foreach (var folder in Fav.Folders)
        {
            var words = DictionaryFavoritesRoot.Ordered(folder)
                .Where(w => !hasFilter || w.Word.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var childNodes = new List<TreeViewNode>();
            var childCount = words.Count;

            foreach (var child in folder.Children)
            {
                var childWords = DictionaryFavoritesRoot.Ordered(child)
                    .Where(w => !hasFilter || w.Word.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (hasFilter && childWords.Count == 0) continue;

                childCount += childWords.Count;
                var childNode = FolderNode(child, childWords.Count, out var childData);
                foreach (var w in childWords) childNode.Children.Add(WordNode(child, w));
                childNodes.Add(childNode);
            }

            if (hasFilter && childCount == 0) continue;
            var node = FolderNode(folder, childCount, out var folderData);
            foreach (var w in words) node.Children.Add(WordNode(folder, w));
            foreach (var c in childNodes) node.Children.Add(c);
            FavoriteTree.RootNodes.Add(node);

            if (folder.Id == _selectedFolderId && folderData is not null) selectedFolderData = folderData;
        }

        // 树已重建，视觉选中态会丢；操作按钮改为跟着「当前收藏夹」走，不再依赖 TreeView.SelectedItem
        _selectedNodeData = selectedFolderData ?? _selectedNodeData;
        ResetFavoriteButtons(_selectedNodeData);
    }

    private void FavoriteTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (args.AddedItems.FirstOrDefault() is not TreeViewNode node || node.Content is not FavNodeData data) return;

        _selectedNodeData = data;
        if (data.Kind == "word" && data.Word.Length > 0)
        {
            _selectedFolderId = data.FolderId;
            _ = SearchWordAsync(data.Word, QueryModes.Word);
        }
        else
        {
            _selectedFolderId = data.Id;
        }
        ResetFavoriteButtons(data);
    }

    private void ResetFavoriteButtons(FavNodeData? selected = null)
    {
        var isFolder = selected?.Kind == "folder";
        var isChild = isFolder && Fav.IsChild(selected!.Id);
        var isDefault = isFolder && selected!.Id == DictionaryFavoritesRoot.DefaultId;

        FavSubFolderButton.IsEnabled = isFolder && !isChild;
        FavRenameButton.IsEnabled = isFolder && !isDefault;
        FavDeleteButton.IsEnabled = selected is not null && !isDefault;
    }

    private async Task<string?> AskFolderNameAsync(string title, string hint, string initial = "")
    {
        var dialog = new DictionaryFolderDialog(title, hint, initial) { XamlRoot = XamlRoot };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary && !dialog.ConfirmedByEnter) return null;
        return dialog.FolderName.Length > 0 ? dialog.FolderName : null;
    }

    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        var name = await AskFolderNameAsync("新建收藏夹", "一级收藏夹下还可以再建二级子收藏夹。");
        if (name is null) return;
        var folder = Fav.AddFolder(name);
        if (folder is null) return;
        _selectedFolderId = folder.Id;
        App.Settings.Save();
        RenderFavorites();
    }

    private async void NewSubFolder_Click(object sender, RoutedEventArgs e)
    {
        var parentId = _selectedNodeData?.Kind == "folder" ? _selectedNodeData.Id : _selectedFolderId;
        var parent = Fav.Find(parentId);
        if (parent is null || Fav.IsChild(parentId)) return;

        var name = await AskFolderNameAsync("新建二级收藏夹", "在「" + parent.Name + "」下建立子分类（两级封顶）。");
        if (name is null) return;
        var folder = Fav.AddFolder(name, parentId);
        if (folder is null) return;
        _selectedFolderId = folder.Id;
        App.Settings.Save();
        RenderFavorites();
    }

    private async void RenameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNodeData?.Kind != "folder") return;
        var folder = Fav.Find(_selectedNodeData.Id);
        if (folder is null || folder.Id == DictionaryFavoritesRoot.DefaultId) return;

        var name = await AskFolderNameAsync("重命名收藏夹", "修改「" + folder.Name + "」的名称。", folder.Name);
        if (name is null) return;
        folder.Name = name;
        App.Settings.Save();
        RenderFavorites();
    }

    private async void DeleteNode_Click(object sender, RoutedEventArgs e)
    {
        var data = _selectedNodeData;
        if (data is null) return;
        if (data.Kind == "folder" && data.Id == DictionaryFavoritesRoot.DefaultId) return;

        string message;
        if (data.Kind == "word")
            message = "从收藏夹中移除「" + data.Word + "」？";
        else
            message = "删除收藏夹「" + data.Label + "」及其中的子夹与单词？单词本身不会丢失。";

        var confirm = new ContentDialog
        {
            Title = "确认删除",
            Content = message,
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        if (data.Kind == "word")
        {
            Fav.Remove(data.Word);
            _selectedNodeData = null;
        }
        else
        {
            Fav.DeleteFolder(data.Id);
            if (_selectedFolderId == data.Id) _selectedFolderId = DictionaryFavoritesRoot.DefaultId;
            _selectedNodeData = null;
        }

        App.Settings.Save();
        SyncFavToggle();
        RenderFavorites();
    }

    // ═══════════════════════ 五、历史 & 收藏详情弹窗 ═══════════════════════

    private async void HistoryDetail_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.Settings.Current;
        settings.DictionaryHistoryAt ??= new List<string>();
        var items = new List<TimelineItem>();
        for (var i = 0; i < settings.DictionaryHistory.Count; i++)
            items.Add(new TimelineItem
            {
                Word = settings.DictionaryHistory[i],
                At = ParseTime(settings.DictionaryHistoryAt, i),
            });

        var picked = await ShowTimelineAsync(items, "历史记录", "按日期查看最近查询，点一条直接查询。");
        if (picked.Length > 0) SubmitQuery(picked);
    }

    private async void FavDetail_Click(object sender, RoutedEventArgs e)
    {
        var items = Fav.AllWords().Select(x => new TimelineItem
        {
            Word = x.Word.Word,
            At = x.Word.AddedAt,
            FolderLabel = x.Folder.Name,
        }).ToList();

        var picked = await ShowTimelineAsync(items, "收藏夹详情", "按收藏日期查看所有收藏单词，点一条直接查询。");
        if (picked.Length > 0) SubmitQuery(picked);
    }

    private async Task<string> ShowTimelineAsync(List<TimelineItem> items, string title, string subtitle)
    {
        var dialog = new DictionaryTimelineDialog { XamlRoot = XamlRoot };
        dialog.Load(items, title, subtitle);
        await dialog.ShowAsync();
        return dialog.PickedWord;
    }

    private static DateTimeOffset ParseTime(List<string> stamps, int index)
    {
        if (index < stamps.Count && DateTimeOffset.TryParse(stamps[index], out var at)) return at;
        return DateTimeOffset.Now;
    }

    // ═══════════════════════ 公用 ═══════════════════════

    private static void ShowNote(InfoBar bar, string note, InfoBarSeverity severity, string extra = "")
    {
        if (note.Length == 0 && extra.Length == 0) return;

        bar.Severity = severity;
        bar.Message = extra.Length > 0 ? note + "（" + extra + "）" : note;
        bar.IsOpen = true;
    }

    private static void CopyText(string text, InfoBar bar, string message)
    {
        if (text.Length == 0) return;

        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            ShowNote(bar, message, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowNote(bar, "复制失败：" + ex.Message, InfoBarSeverity.Error);
        }
    }

    private void Remember(string word)
    {
        if (word.Length == 0) return;

        var settings = App.Settings.Current;
        settings.DictionaryHistoryAt ??= new List<string>();
        while (settings.DictionaryHistoryAt.Count < settings.DictionaryHistory.Count)
            settings.DictionaryHistoryAt.Add(DateTimeOffset.Now.ToString("O"));

        var index = settings.DictionaryHistory.FindIndex(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            settings.DictionaryHistory.RemoveAt(index);
            settings.DictionaryHistoryAt.RemoveAt(index);
        }

        settings.DictionaryHistory.Insert(0, word);
        settings.DictionaryHistoryAt.Insert(0, DateTimeOffset.Now.ToString("O"));

        while (settings.DictionaryHistory.Count > HistoryLimit) settings.DictionaryHistory.RemoveAt(settings.DictionaryHistory.Count - 1);
        while (settings.DictionaryHistoryAt.Count > HistoryLimit) settings.DictionaryHistoryAt.RemoveAt(settings.DictionaryHistoryAt.Count - 1);

        App.Settings.Save();
        RenderHistoryCount();
    }

    private void RenderHistoryCount()
    {
        var count = App.Settings.Current.DictionaryHistory.Count;
        HistoryCard.Description = count > 0 ? $"按日期查看最近查询（{count} 条）" : "按日期查看最近查询";
    }

    private void HubAiEntry_Click(object sender, RoutedEventArgs e) => AiFlyout.Toggle();
}
