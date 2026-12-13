using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Controls;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services.Docs;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 文档正文页（需求 15）。
///
/// <para>
/// 进来先确保这篇的正文已缓存（<see cref="DocLibrary.EnsureContentAsync"/>：内容没变就不联网），
/// 再交给 <see cref="DocView"/> 渲染。正文缓存是无扩展名的随机文件，只有本程序知道怎么读。
/// </para>
/// <para>
/// ⚠️ 链接可能指向一篇还没同步过的文章（比如刚投稿、或本机从没进过文档库）：
/// 找不到就先同步一次清单再找，别直接报"不存在"。
/// </para>
/// </summary>
public sealed partial class DocArticlePage : Page
{
    private readonly DocView _view = new();

    private DocArticle? _article;
    private string _id = "";
    private CancellationTokenSource? _cts;
    private bool _loading;

    public DocArticlePage()
    {
        InitializeComponent();
        DocHost.Content = _view;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _id = e.Parameter as string ?? "";

        // 左侧目录是现算的（DocLibrary.Articles），后台同步回新清单时得跟着重建，
        // 否则停在文章页里看到的还是进来那一刻的旧目录。
        DocLibrary.Changed -= OnLibraryChanged;
        DocLibrary.Changed += OnLibraryChanged;

        _ = LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        DocLibrary.Changed -= OnLibraryChanged;
        _cts?.Cancel();
    }

    private void OnLibraryChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_article is { IsCnel: true }) BuildDocList();
    });

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        ShowLoading("正在读取文档正文。");

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            var article = DocLibrary.Find(_id);
            if (article is null)
            {
                // 本机清单可能是空的（从没进过文档库页面）：先同步一次再找
                ShowLoading("正在检查电教指南库。");
                await DocLibrary.SyncAsync(force: false, progress: null, ct: ct);
                article = DocLibrary.Find(_id);
            }

            // CNEL 的文章不在 GitHub 仓库里：按 id 单独补一次（1 个请求）
            if (article is null)
            {
                ShowLoading("正在检查 CNEL 文档。");
                article = await DocLibrary.EnsureCnelArticleAsync(_id, ct);
            }

            if (article is null)
            {
                ShowError("这篇文档不在当前的电教指南库里。它可能已经下架，或者链接写错了。");
                return;
            }

            _article = article;
            ApplyHeader(article);
            ApplySidebar(article);

            var progress = new Progress<string>(message => LoadingText.Text = message);
            var content = await DocLibrary.EnsureContentAsync(article.Id, progress, ct);
            ct.ThrowIfCancellationRequested();

            ShowLoading("正在排版。");
            _view.Clear();
            await _view.RenderAsync(content, ct);

            HideOverlays();
        }
        catch (OperationCanceledException)
        {
            // 用户已经离开这一页
        }
        catch (Exception ex)
        {
            AppLog.Exception("docs", ex, $"打开文档 {_id}");
            ShowError("正文读取失败，可能是网络不通或仓库暂时无法访问。检查网络后可以点「重试」。");
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyHeader(DocArticle article)
    {
        TitleText.Text = article.Title;

        var parts = new List<string>();

        // 署名（CNEL 的要求）：来源与作者都要露出来，原文另有按钮
        if (article.IsCnel) parts.Add("来源：" + article.SourceLabel);
        parts.Add("作者：" + (article.Author.Length > 0 ? article.Author : "未署名"));
        if (article.Chapter.Length > 0) parts.Add(article.Chapter);
        if (article.DisplayDate.Length > 0) parts.Add(article.DisplayDate);
        parts.Add(article.TypeLabel);
        if (article.Tags.Count > 0) parts.Add(string.Join(" / ", article.Tags));

        MetaText.Text = string.Join("　·　", parts);

        SourceButtonText.Text = article.IsCnel ? "查看原文" : "查看源文件";
        SubmitButton.Visibility = article.IsCnel ? Visibility.Collapsed : Visibility.Visible;
        SourceButton.IsEnabled = true;
    }

    /// <summary>
    /// CNEL 来源才给左侧文档列表（2026-12-05）：原来进文章页就只能靠左上角返回，
    /// 查相邻几篇要来回跳。官方文档保持原样 —— 它本来就是按章分页的。
    /// </summary>
    private void ApplySidebar(DocArticle article)
    {
        if (!article.IsCnel)
        {
            SideColumn.Width = new GridLength(0);
            SidePane.Visibility = Visibility.Collapsed;
            return;
        }

        SideColumn.Width = new GridLength(300);
        SidePane.Visibility = Visibility.Visible;
        BuildDocList();
    }

    private void BuildDocList()
    {
        DocList.Children.Clear();

        // 与总览页同一份分组规则（章 → 小节 → 文章），不另造一套顺序。
        var articles = DocLibrary.Articles.Where(a => a.IsCnel).ToList();
        if (articles.Count == 0) return;

        foreach (var group in DocLibraryPage.BuildGroups(articles))
            AddNavNode(group, 0);
    }

    private void AddNavNode(DocNavItem item, double indent)
    {
        if (item.Article is { } leaf)
        {
            DocList.Children.Add(DocButton(leaf, item.Label, indent));
            return;
        }

        DocList.Children.Add(new TextBlock
        {
            Text = item.Label,
            FontSize = indent <= 0 ? 12 : 11.5,
            FontWeight = indent <= 0 ? FontWeights.SemiBold : FontWeights.Normal,
            Opacity = indent <= 0 ? 0.75 : 0.55,
            Margin = new Thickness(6 + indent, indent <= 0 ? 16 : 10, 0, 4),
            TextWrapping = TextWrapping.Wrap,
        });

        foreach (var child in item.Children)
            AddNavNode(child, indent + 12);
    }

    private Button DocButton(DocArticle article, string label, double indent)
    {
        var current = string.Equals(article.Id, _id, StringComparison.Ordinal);

        var button = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10 + indent, 6, 8, 6),
            FontSize = 12.5,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Background = current
                ? Services.ThemeBrush.Get(this, "SubtleFillColorSecondaryBrush")
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };

        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) =>
        {
            if (!string.Equals(article.Id, _id, StringComparison.Ordinal))
                Frame.Navigate(typeof(DocArticlePage), article.Id, NavTransitions.Enter(Frame, typeof(DocArticlePage)));
        };

        return button;
    }

    private void ShowLoading(string message)
    {
        LoadingText.Text = message;
        LoadingPanel.Visibility = Visibility.Visible;
        ErrorPanel.Visibility = Visibility.Collapsed;
        BodyScroll.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
        LoadingPanel.Visibility = Visibility.Collapsed;
        BodyScroll.Visibility = Visibility.Collapsed;
    }

    private void HideOverlays()
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        BodyScroll.Visibility = Visibility.Visible;
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void Source_Click(object sender, RoutedEventArgs e)
    {
        if (_article is not null) App.MainWindow?.OpenExternal(DocLibrary.SourceUrl(_article));
    }

    private void Submit_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenExternal(DocLibrary.SubmitUrl(TitleText.Text));
}
