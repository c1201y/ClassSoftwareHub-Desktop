using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Core.Dictionary;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Dictionary;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 查阅单词的小浮窗（2026-12-27 单列重排，560×560）。
/// <para>
/// 侧边栏「查阅」按钮走 <see cref="Show"/>（约定不能改名）。单列：顶部固定输入 + 类型选择 +
/// 历史记录 / 收藏夹入口，结果在其下滚动；词条、中文候选、翻译和主页面同一套排版与字号，
/// 词源、翻译、收藏与历史全部复用 <see cref="DictionaryService"/> 与共享存档。
/// </para>
/// <para>⚠️ 关掉 = 真销毁，跟哈希校验窗一致。</para>
/// </summary>
public sealed partial class QuickLookupWindow : Window
{
    private const int WidthDip = 560;
    private const int HeightDip = 560;
    private const int HistoryLimit = 10;

    private static QuickLookupWindow? _instance;

    private AppWindow? _appWindow;
    private bool _wordBusy;
    private int _suggestToken;
    private bool _placed;
    private DictEntry? _lastEntry;

    private Style SecondaryTextStyle => (Style)Root.Resources["QuickSecondaryTextStyle"];

    private QuickLookupWindow()
    {
        InitializeComponent();

        var settings = App.Settings.Current;
        settings.DictionaryHistoryAt ??= new List<string>();
        settings.DictionaryFavorites ??= new DictionaryFavoritesRoot();
        settings.DictionaryFavorites.EnsureDefault();

        Configure();

        // ⚠️ Window 本身没有 Loaded 事件，要挂到根元素上
        Root.Loaded += (_, _) => WordBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// 摊开这扇窗；已经开着就调到前面。
    /// <para>⚠️ 方法名 <c>Show</c> 是约定：<c>ToolSidebarWindow</c> 按名字反射调用，改名会静默失效。</para>
    /// </summary>
    public static void Show()
    {
        try
        {
            _instance ??= new QuickLookupWindow();
            _instance.BringUp();
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "打开查阅单词窗口");
        }
    }

    /// <summary>退出应用时真正销毁（由 MainWindow 的退出链路调用；没开过就什么都不做）。</summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("QuickLookupWindow", "Views/QuickLookupWindow.xaml.cs:84", __ex); }
    }

    // ── 窗口配置 ─────────────────────────────────────────────────────────

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "查阅单词";

            if (_appWindow.Presenter is OverlappedPresenter p)
            {
                p.IsResizable = true;
                p.IsMaximizable = false;
                p.IsMinimizable = false;
            }

            WindowChrome.HideMinimizeMaximizeButtons(hwnd);
            ModernWindow.ApplyTitleBar(this, TitleBarHost, Root);
            BackdropHost.Apply(this, Root, App.Settings.Current.Backdrop);
            ThemeHost.Apply(Root);

            ApplySize();
            Closed += (_, _) => _instance = null;
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "查阅单词窗口初始化");
        }
    }

    private void ApplySize()
    {
        if (_appWindow is null) return;

        try
        {
            var scale = Scale();
            var work = DisplayArea.Primary.WorkArea;

            var maxW = work.Width / scale - 40;
            var maxH = work.Height / scale - 60;

            var w = Math.Clamp(WidthDip, 460, Math.Max(460, maxW));
            var h = Math.Clamp(HeightDip, 420, Math.Max(420, maxH));

            _appWindow.ResizeClient(new SizeInt32((int)Math.Round(w * scale), (int)Math.Round(h * scale)));
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict-window", "查阅单词窗尺寸设置失败：" + ex.Message);
        }
    }

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private void CenterOnScreen()
    {
        if (_appWindow is null) return;

        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var size = _appWindow.Size;
            _appWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - size.Width) / 2),
                work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict-window", "查阅单词窗定位失败：" + ex.Message);
        }
    }

    private void BringUp()
    {
        try
        {
            if (!_placed)
            {
                CenterOnScreen();
                _placed = true;
            }
            Activate();
            WordBox.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            AppLog.Warning("dict-window", "查阅单词窗显示失败：" + ex.Message);
        }
    }

    // ── 输入与分派 ───────────────────────────────────────────────────────

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WordBox is null) return;   // InitializeComponent 期间 SelectedIndex=0 会先触发一次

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
        if (LexiconFormat.HasChinese(text) || text.Trim().Length == 0)
        {
            sender.ItemsSource = null;
            return;
        }

        await LocalLexicon.EnsureLoadedAsync();
        if (token != _suggestToken) return;

        var list = LocalLexicon.Suggest(text, 6);
        sender.ItemsSource = list.Count > 0 ? list : null;
    }

    private void WordBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        sender.ItemsSource = null;
        sender.IsSuggestionListOpen = false;
        SubmitQuery(args.ChosenSuggestion as string ?? args.QueryText);
    }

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
        NoticeBar.IsOpen = false;
        try
        {
            var result = await DictionaryService.LookupAsync(text, mode);
            if (result.Found)
            {
                if (result.Entry!.IsZhToEn) RenderChineseCandidates(result.Entry);
                else RenderWord(result.Entry);
                Remember(text);
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                _lastEntry = null;
                ResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "浮窗查询单词");
            ShowNote(NoticeBar, "查询时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    private async Task LookupChineseWordsAsync(string text)
    {
        if (_wordBusy) return;
        _wordBusy = true;
        NoticeBar.IsOpen = false;
        try
        {
            var result = await DictionaryService.LookupAsync(text, QueryModes.Word);
            if (result.Entry is { IsZhToEn: true, Senses.Count: > 0 })
            {
                RenderChineseCandidates(result.Entry);
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Informational);
            }
            else if (result.Translation is { IsEmpty: false })
            {
                RenderTranslation(result.Translation);
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                _lastEntry = null;
                ResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "浮窗查询中文词语");
            ShowNote(NoticeBar, "查询时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    private async Task TranslateAsync(string text)
    {
        if (_wordBusy) return;
        _wordBusy = true;
        NoticeBar.IsOpen = false;
        try
        {
            var result = await DictionaryService.LookupAsync(text, QueryModes.Sentence);
            if (result.Translation is { IsEmpty: false })
            {
                RenderTranslation(result.Translation);
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Informational);
            }
            else
            {
                ResultScroll.Visibility = Visibility.Collapsed;
                ShowNote(NoticeBar, result.Note, InfoBarSeverity.Warning, result.Error);
            }
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "浮窗翻译句子");
            ShowNote(NoticeBar, "翻译时出错：" + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _wordBusy = false;
        }
    }

    // ── 渲染 ─────────────────────────────────────────────────────────────

    private void RenderChineseCandidates(DictEntry entry)
    {
        _lastEntry = null;
        ChineseCandidatePanel.Children.Clear();
        foreach (var sense in entry.Senses)
        {
            var link = new HyperlinkButton
            {
                Content = sense.Text,
                FontSize = 19,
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
        ResultScroll.Visibility = Visibility.Visible;
        ResultScroll.ChangeView(0, 0, null);
    }

    private void RenderWord(DictEntry entry)
    {
        _lastEntry = entry;

        WordText.Text = entry.Word;
        PhoneticText.Text = entry.Phonetic;
        PhoneticText.Visibility = entry.Phonetic.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WordSource.Text = entry.SourceLabel;
        SpeakButton.Visibility = entry.IsZhToEn ? Visibility.Collapsed : Visibility.Visible;
        SyncFavToggle();

        SensePanel.Children.Clear();
        for (var i = 0; i < entry.Senses.Count; i++)
        {
            if (i > 0 && !entry.IsZhToEn) SensePanel.Children.Add(new Border { Style = (Style)Root.Resources["QuickDividerStyle"] });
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
        ResultScroll.Visibility = Visibility.Visible;
        ResultScroll.ChangeView(0, 0, null);
    }

    private void RenderForms(DictEntry entry)
    {
        FormsPanel.Children.Clear();
        foreach (var form in entry.Forms)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock
            {
                Text = form.Name,
                FontSize = 14,
                Style = SecondaryTextStyle,
                MinWidth = 86,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var link = new HyperlinkButton
            {
                Content = form.Value,
                FontSize = 15,
                Padding = new Thickness(0),
            };
            link.Click += (_, _) => CopyText(form.Value, NoticeBar, "已复制「" + form.Value + "」。");
            row.Children.Add(link);
            FormsPanel.Children.Add(row);
        }
        FormsBlock.Visibility = entry.Forms.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderDerivatives(DictEntry entry)
    {
        DerivativePanel.Children.Clear();
        foreach (var item in entry.Derivatives)
        {
            var row = new Grid { ColumnSpacing = 8 };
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
                    MinWidth = 42,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(pos, 0);
                row.Children.Add(pos);
            }

            var word = new HyperlinkButton
            {
                Content = item.Word,
                FontSize = 15,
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

    private void RenderPhrases(DictEntry entry)
    {
        PhrasePanel.Children.Clear();
        foreach (var phrase in entry.Phrases)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = phrase.En, FontSize = 15, IsTextSelectionEnabled = true });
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

    private FrameworkElement BuildSense(DictSense sense, bool zhToEn)
    {
        if (zhToEn)
        {
            var link = new HyperlinkButton
            {
                Content = sense.Text,
                FontSize = 18,
                Padding = new Thickness(0, 1, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            link.Click += (_, _) => CopyText(sense.Text, NoticeBar, "已复制「" + sense.Text + "」。");
            return link;
        }

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (sense.Pos.Length > 0)
        {
            var pos = new TextBlock
            {
                Text = sense.Pos,
                FontSize = 15,
                Style = SecondaryTextStyle,
                MinWidth = 42,
                Margin = new Thickness(0, 3, 0, 0),
            };
            Grid.SetColumn(pos, 0);
            row.Children.Add(pos);
        }

        var body = BuildSenseText(sense.Text);
        Grid.SetColumn(body, sense.Pos.Length > 0 ? 1 : 0);
        Grid.SetColumnSpan(body, sense.Pos.Length > 0 ? 1 : 2);
        row.Children.Add(body);
        return row;
    }

    /// <summary>多义项按分号拆成编号分点，和主页面一致。</summary>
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
                IsTextSelectionEnabled = true,
            };
        }

        var panel = new StackPanel { Spacing = 3 };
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
                MinWidth = 26,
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

    private FrameworkElement BuildExample(DictExample example)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = example.En,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        });
        if (example.Zh.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = example.Zh,
                FontSize = 14,
                Style = SecondaryTextStyle,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        return stack;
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
        ResultScroll.Visibility = Visibility.Visible;
        ResultScroll.ChangeView(0, 0, null);
    }

    // ── 词条操作 / 收藏 / 历史 ───────────────────────────────────────────

    private void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (_lastEntry is null) return;
        Pronunciation.Play(_lastEntry.Word);
    }

    private void CopyWord_Click(object sender, RoutedEventArgs e)
        => CopyText(BuildCopyText(_lastEntry), NoticeBar, "已复制到剪贴板。");

    private static string BuildCopyText(DictEntry? entry)
    {
        if (entry is null) return "";
        var sb = new StringBuilder();
        sb.Append(entry.Word);
        if (entry.Phonetic.Length > 0) sb.Append(' ').Append(entry.Phonetic);
        sb.AppendLine();
        foreach (var s in entry.Senses)
        {
            if (s.Pos.Length > 0) sb.Append(s.Pos).Append(' ');
            sb.AppendLine(s.Text);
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
        foreach (var ex in entry.Examples)
        {
            sb.AppendLine().AppendLine(ex.En);
            if (ex.Zh.Length > 0) sb.AppendLine(ex.Zh);
        }
        return sb.ToString().TrimEnd();
    }

    private void CopyTranslation_Click(object sender, RoutedEventArgs e)
        => CopyText(TransTarget.Text, NoticeBar, "已复制译文。");

    private DictionaryFavoritesRoot Fav => App.Settings.Current.DictionaryFavorites;

    private void SyncFavToggle()
    {
        if (_lastEntry is null) return;
        var fav = Fav.Contains(_lastEntry.Word);
        FavToggle.IsChecked = fav;
        FavToggle.Content = fav ? "已收藏" : "收藏";
    }

    private void FavToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_lastEntry is null)
        {
            FavToggle.IsChecked = false;
            return;
        }
        ShowFolderPicker(FavToggle, _lastEntry.Word);
    }

    private void ShowFolderPicker(FrameworkElement anchor, string word)
    {
        var already = Fav.Contains(word);
        var panel = new StackPanel { MinWidth = 220, Spacing = 2 };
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
            btn.Click += (_, _) => Fav.Move(word, folder.Id);
            panel.Children.Add(btn);
        }

        foreach (var folder in Fav.Folders)
        {
            AddFolder(folder, 0);
            foreach (var child in folder.Children) AddFolder(child, 22);
        }

        panel.Children.Add(new Border { Style = (Style)Root.Resources["QuickDividerStyle"], Margin = new Thickness(0, 4, 0, 4) });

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
            var dialog = new DictionaryFolderDialog("新建收藏夹", "新建后直接收藏到该收藏夹。") { XamlRoot = Root.XamlRoot };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary && !dialog.ConfirmedByEnter) return;
            if (dialog.FolderName.Length == 0) return;
            var folder = Fav.AddFolder(dialog.FolderName);
            if (folder is null) return;
            Fav.Move(word, folder.Id);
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
            SyncFavToggle();
        };
        flyout.ShowAt(anchor);
    }

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.Settings.Current;
        settings.DictionaryHistoryAt ??= new List<string>();
        var items = new List<TimelineItem>();
        for (var i = 0; i < settings.DictionaryHistory.Count; i++)
        {
            var at = i < settings.DictionaryHistoryAt.Count && DateTimeOffset.TryParse(settings.DictionaryHistoryAt[i], out var parsed)
                ? parsed
                : DateTimeOffset.Now;
            items.Add(new TimelineItem { Word = settings.DictionaryHistory[i], At = at });
        }

        var dialog = new DictionaryTimelineDialog { XamlRoot = Root.XamlRoot };
        dialog.Load(items, "历史记录", "按日期查看最近查询，点一条直接查询。");
        await dialog.ShowAsync();
        if (dialog.PickedWord.Length > 0) SubmitQuery(dialog.PickedWord);
    }

    /// <summary>跳到主界面的「查阅单词」页（收藏夹在那里维护）。</summary>
    private void OpenFavorites_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var main = App.MainWindow;
            if (main is null) return;
            main.ShowFromTray();
            main.Shell.NavigateTo("dictionary");
        }
        catch (Exception ex)
        {
            AppLog.Exception("dict-window", ex, "从浮窗跳转到查阅单词页");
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
    }

    // ── 公用 ─────────────────────────────────────────────────────────────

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
}
