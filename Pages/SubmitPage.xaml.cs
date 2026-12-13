using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services.License;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 提交软件（原生版，不再用 WebView2）。
/// 提交流程跟网页版一致：POST 到自建 Worker（带服务端令牌）→ 仓库 submissions/ 草稿 → 审核 Issue → 合并上架。
/// 入口按顺序回退、记住上次成功的入口；连不上时内容存本机，可重试 / 下载 JSON / 复制 / 去 GitHub 提 PR。
/// </summary>
public sealed partial class SubmitPage : Page
{
    /// <summary>提交入口与选路逻辑都在 <see cref="Services.SubmitEndpoint"/>：投稿与 OSS 直传签名共用一份。</summary>
    private static int SubmitTimeoutMs => Services.SubmitEndpoint.TimeoutMs;
    /// <summary>站点仓库的 submissions 目录（兜底走 GitHub 新建文件页）。</summary>
    private const string RepoNewFileUrl = "https://github.com/c1201y/ClassSoftwareHub/new/main/submissions";
    /// <summary>合法校验值位数：32=MD5 / 40=SHA-1 / 56=SHA-224 / 64=SHA-256 / 96=SHA-384 / 128=SHA-512</summary>
    private static readonly int[] HashLengths = { 32, 40, 56, 64, 96, 128 };

    // 投稿是受保护路由，必须带身份头 → 走认证处理器（见 Services/License/AuthHandler.cs）
    private static readonly HttpClient Http = new(new AuthHandler(new HttpClientHandler()));

    private static string DataDir => Core.AppPaths.DataDir;
    private static string DraftFile => System.IO.Path.Combine(DataDir, "submit-draft.json");

    private sealed class DownloadDraft
    {
        public string Platform = "";
        public string Size = "";
        public string Note = "";
        public string Url = "";
        public string Hash = "";

        /// <summary>用户在「下载方式」里显式选的 kind；空串＝自动识别，提交时不写这个字段。</summary>
        public string Kind = "";
    }

    /// <summary>
    /// 「下载方式」下拉的选项 —— 与网页端提交页 SubmitPage.vue 的 downloadKindItems **同一套**，
    /// 顺序也一样：第 0 项是「自动识别」（不写 kind，交给详情页按链接推断），其余对应
    /// Data/DownloadLinkKind.cs 里的 DownloadKind。
    /// ⛔ 两边选项必须一致，否则同一份提交数据在网页端与桌面端会长得不一样。
    /// </summary>
    private static readonly (string Label, string Kind)[] DownloadKinds =
    {
        ("自动识别（按链接判断）", ""),
        ("官网直链 / 直接下载", "file"),
        ("网页跳转", "netdisk"),
        ("应用商店", "store"),
    };

    /// <summary>
    /// 一稿最多几条下载项 —— 与网页端 <c>SubmitPage.vue</c> 的 <c>MAX_DOWNLOADS = 5</c> 一致。
    /// 这是提交数据的约定（服务端与审核都按这个口径），桌面端不能比网页端更宽松。
    /// </summary>
    private const int MaxDownloads = 5;

    /// <summary>kind 值 → 下拉索引；空串（自动）返回 -1，让占位文案显示出来（与网页端一致）。</summary>
    private static int KindIndexOf(string kind)
    {
        if (kind.Length == 0) return -1;
        for (var i = 1; i < DownloadKinds.Length; i++)
            if (DownloadKinds[i].Kind == kind) return i;
        return -1;
    }

    /// <summary>
    /// 一张下载项卡片里的输入框与下拉。
    /// ⛔ 存引用而不是「遍历卡片按顺序取第 N 个」—— 直链那行外面多包了一层 StackPanel，
    /// 早期按遍历顺序取会把直链填进校验值框（2026-10-09 用户报的恢复草稿错位）。
    /// </summary>
    private sealed class DownloadFields
    {
        public TextBox Platform = null!;
        public TextBox Size = null!;
        public TextBox Note = null!;
        public TextBox Url = null!;
        public TextBox Hash = null!;
        public ComboBox Kind = null!;
    }

    private readonly List<DownloadDraft> _downloads = new();
    /// <summary>每张下载项卡片里五个输入框的引用，**按字段语义**存，⛔别再靠遍历顺序取第 N 个。</summary>
    private readonly List<DownloadFields> _fields = new();
    private readonly List<Border> _cards = new();
    private readonly List<TextBlock> _titles = new();
    private bool _busy;
    /// <summary>连不上时留存的那份 payload（兜底面板用）。</summary>
    private Dictionary<string, object?>? _pending;

    public SubmitPage()
    {
        InitializeComponent();

        foreach (var category in App.Content.Categories)
            CategoryCombo.Items.Add(new ComboBoxItem { Content = category.Name, Tag = category.Key });
        CategoryCombo.SelectedIndex = -1;

        BuildPlatformChecks();

        AddDownload();
        RefreshDraftButton();
    }

    /// <summary>
    /// 内容还没同步下来时用的平台兜底清单（与 软件数据/platforms.json 顶层 key/顺序一致）。
    /// 没有它的话首启直接进提交页会一条都勾不上，等于提交被卡死。
    /// </summary>
    private static readonly (string Key, string Name)[] DefaultPlatforms =
    {
        ("windows", "Windows"),
        ("macos", "macOS"),
        ("linux", "Linux"),
        ("android", "Android"),
        ("ios", "iOS"),
        ("web", "网页版"),
    };

    /// <summary>
    /// 适用系统复选框：平台清单取自 <see cref="ContentStore.Platforms"/>（= 软件数据/platforms.json）。
    /// 数据到位后以文件为准 —— 文件里新增平台会自动多出一个框，不用改这里。
    /// </summary>
    private void BuildPlatformChecks()
    {
        var platforms = App.Content.Platforms.Count > 0
            ? App.Content.Platforms.Select(p => (p.Key, p.Name)).ToList()
            : DefaultPlatforms.Select(p => (p.Key, p.Name)).ToList();

        PlatformChecks.Children.Clear();
        foreach (var (key, name) in platforms)
            PlatformChecks.Children.Add(new CheckBox { Content = name, Tag = key, MinWidth = 0 });
    }

    /// <summary>当前勾选的平台 key（保持复选框顺序，便于和网页端产出一致）。</summary>
    private List<string> SelectedPlatforms()
        => PlatformChecks.Children
            .OfType<CheckBox>()
            .Where(c => c.IsChecked == true)
            .Select(c => c.Tag as string ?? "")
            .Where(k => k.Length > 0)
            .ToList();

    // ══════════ 下载项 ══════════
    private void AddDownload_Click(object sender, RoutedEventArgs e) => AddDownload();

    private void AddDownload()
    {
        // 与网页端 MAX_DOWNLOADS（= 5）同一口径：这是提交数据的约定，超限的投稿服务端不收
        if (_downloads.Count >= MaxDownloads) return;

        var draft = new DownloadDraft();
        _downloads.Add(draft);

        var stack = new StackPanel { Spacing = 12 };

        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var remove = new Button { Content = "删除", Padding = new Thickness(10, 0, 10, 0), FontSize = 13 };
        remove.Click += (_, _) => RemoveDownload(draft);
        Grid.SetColumn(remove, 1);
        head.Children.Add(title);
        head.Children.Add(remove);
        stack.Children.Add(head);

        var platformBox = Field("平台（如 Windows x64 安装版）", "Windows x64 安装版", null, value => draft.Platform = value);
        stack.Children.Add(platformBox);

        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sizeBox = Field("体积", "如 1.6 MB", null, value => draft.Size = value);
        var noteBox = Field("备注", "如 便携版 / 需要管理员权限", null, value => draft.Note = value);
        row.Children.Add(sizeBox);
        Grid.SetColumn(noteBox, 1);
        row.Children.Add(noteBox);
        stack.Children.Add(row);

        // 直链一行：输入框占满，上传按钮贴在它右侧（排法照「从 GitHub 读取」那一行）
        var urlBar = new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = 1,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        // 说明行**不能**塞进 TextBox.Description —— 那样按钮的「底边对齐」会跟着一起被顶下去，
        // 看起来就跟输入框错位了（2026-10-06 Nick 抓的）。它得是这一行的独立兄弟，且要跟输入框贴紧。
        var urlHint = new TextBlock
        {
            FontSize = 12,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Text = "没有自己的网盘就点右侧按钮，把文件传到本站存储；上传成功后这行会锁住。",
        };

        var urlGrid = new Grid { ColumnSpacing = 10 };
        urlGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        urlGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var urlBox = Field("下载直链 *", "https://…/setup.exe", null, value => draft.Url = value);

        // 下载方式（对应网页端提交页同一个下拉）：决定详情页那颗按钮写「下载」还是
        // 「前往网盘 / 前往官网」。默认 -1 ＝不选 ＝自动识别，提交时不写 kind 字段。
        // ⚠️ 在这里就建好（比直链那一行早），是因为上传成功后要立刻把它拨到「文件直链」。
        var kindCombo = new ComboBox
        {
            Header = "下载方式",
            PlaceholderText = DownloadKinds[0].Label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // ⛔ 必须先填项、再置 -1：SelectedIndex 在空集合上设 -1 会被后续 Add 顶成 0
            SelectedIndex = -1,
        };
        foreach (var (label, _) in DownloadKinds)
            kindCombo.Items.Add(new ComboBoxItem { Content = label });
        kindCombo.SelectedIndex = -1;
        kindCombo.SelectionChanged += (_, _) =>
            draft.Kind = kindCombo.SelectedIndex >= 1 ? DownloadKinds[kindCombo.SelectedIndex].Kind : "";

        var uploadButton = new Button { Content = "上传", MinWidth = 90, VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumn(uploadButton, 1);
        uploadButton.Click += async (_, _) =>
        {
            var picked = await PickFileAsync("选择要上传到本站的文件", new[] { "*" });
            if (picked is null) return;

            await UploadToSiteAsync(picked.Path, Services.OssPurpose.File, uploadButton, urlBar, urlHint, url =>
            {
                draft.Url = url;
                urlBox.Text = url;
                // 键是服务端生成的，手改一个字符就失效 ⇒ 锁住（跟网页版一样）
                urlBox.IsReadOnly = true;
                // ⛔ 必须显式标「文件直链」：`oss://` 键推断不出类型，停在「自动识别」会被
                //    当成网页跳转，详情页点一下就把人带走 —— 正是用户报的「上传了还要管直链」。
                //    网页端同一处也是这么做的（SubmitPage.vue：kindIndex = 1）。
                draft.Kind = "file";
                kindCombo.SelectedIndex = 1;
            });
        };

        urlGrid.Children.Add(urlBox);
        urlGrid.Children.Add(uploadButton);
        // 输入框行 + 进度条 + 说明/状态行三件贴成一小块（间距 4，跟 TextBox 自带说明行的观感一致）
        var urlBlock = new StackPanel { Spacing = 4 };
        urlBlock.Children.Add(urlGrid);
        urlBlock.Children.Add(urlBar);
        urlBlock.Children.Add(urlHint);
        stack.Children.Add(urlBlock);
        stack.Children.Add(kindCombo);

        var hashBox = Field("校验值（选填，用于防篡改）", "纯十六进制，算法按位数自动识别", null, value => draft.Hash = value);
        stack.Children.Add(hashBox);

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            BorderThickness = new Thickness(1),
            BorderBrush = Res("CardStrokeColorDefaultBrush"),
            Background = Res("CardBackgroundFillColorDefaultBrush"),
            Child = stack,
        };

        _cards.Add(card);
        _fields.Add(new DownloadFields { Platform = platformBox, Size = sizeBox, Note = noteBox, Url = urlBox, Hash = hashBox, Kind = kindCombo });
        _titles.Add(title);
        DownloadsHost.Children.Add(card);
        RenumberDownloads();
        SyncAddButton();
    }

    private void RemoveDownload(DownloadDraft draft)
    {
        if (_downloads.Count <= 1) return;   // 至少留一项（跟网页版一致）
        var index = _downloads.IndexOf(draft);
        if (index < 0) return;
        _downloads.RemoveAt(index);
        _fields.RemoveAt(index);
        DownloadsHost.Children.Remove(_cards[index]);
        _cards.RemoveAt(index);
        _titles.RemoveAt(index);
        RenumberDownloads();
        SyncAddButton();
    }

    private void RenumberDownloads()
    {
        for (var i = 0; i < _titles.Count; i++) _titles[i].Text = $"下载项 {i + 1}";
    }

    /// <summary>下载项到上限就把「添加」按钮灰掉（跟网页端同一表现，别让人点了没反应）。</summary>
    private void SyncAddButton() => AddDownloadButton.IsEnabled = _downloads.Count < MaxDownloads;

    private TextBox Field(string header, string placeholder, string? description, Action<string>? onText)
    {
        var box = new TextBox
        {
            Header = header,
            PlaceholderText = placeholder,
            Description = description ?? "",
        };
        if (onText is not null) box.TextChanged += (_, _) => onText(box.Text);
        return box;
    }

    private Brush Res(string key) => Services.ThemeBrush.Get(this, key);

    // ══════════ 上传到本站（OSS 直传，与网页版同一套协议） ══════════
    //
    // 链路：向 /api/oss-sign 要一条一次性预签名 PUT 地址 → 客户端直传 OSS（进度就是这一步的）
    //       → 回填对象键。软件包落 upload/ 前缀、下载时走票据闸门；图标落 icon/ 前缀、公开只读。
    // 为什么要它：投稿人不必自己准备网盘或 GitHub Releases，站点代管文件本体。

    /// <summary>图标：选本地图片 → 本地压到 128 px → 上传 → 回填公开只读地址。</summary>
    private async void IconUpload_Click(object sender, RoutedEventArgs e)
    {
        var picked = await PickFileAsync("选择图标图片",
            new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico" }, PickerLocationId.PicturesLibrary);
        if (picked is null) return;

        long size = 0;
        try { size = (long)(await picked.GetBasicPropertiesAsync()).Size; } catch { /* 拿不到大小就照常往下走 */ }
        if (size > Services.OssUpload.IconInputMaxBytes)
        {
            IconUploadHint.Text = $"这张图有 {HumanSize(size)}，请换一张小一些的"
                                  + $"（上限 {HumanSize(Services.OssUpload.IconInputMaxBytes)}）。";
            IconUploadHint.Visibility = Visibility.Visible;
            return;
        }

        // 缩不了（不是图片 / 编解码器不认 / 压完更大）就用原文件 —— 压缩只是优化，不是门槛
        var shrunken = await Services.IconResize.ShrinkToTempAsync(picked.Path);
        try
        {
            await UploadToSiteAsync(shrunken ?? picked.Path, Services.OssPurpose.Icon,
                IconUploadButton, null, IconUploadHint, url => IconBox.Text = url);
        }
        finally
        {
            if (shrunken is not null)
            {
                try { File.Delete(shrunken); } catch { /* 删不掉就留给系统清临时目录 */ }
            }
        }
    }

    /// <summary>把文件传到站点 OSS，并把进度、结果、失败原因都写到给定的控件上。</summary>
    private async Task UploadToSiteAsync(
        string filePath,
        Services.OssPurpose purpose,
        Button button,
        ProgressBar? bar,
        TextBlock hint,
        Action<string> onDone)
    {
        button.IsEnabled = false;
        if (bar is not null)
        {
            bar.Value = 0;
            bar.IsIndeterminate = true;
            bar.Visibility = Visibility.Visible;
        }
        hint.Visibility = Visibility.Visible;
        hint.Text = "正在准备上传…";

        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var meter = new Views.Submit.UploadFeedback.Meter();

        try
        {
            var progress = new Progress<Services.UploadProgress>(p =>
            {
                if (bar is not null)
                {
                    bar.Value = p.Fraction;
                    bar.IsIndeterminate = false;
                }
                hint.Text = meter.Format(p);
            });

            var result = await Services.OssUpload.UploadAsync(filePath, purpose, progress,
                stage: (text, indeterminate) => queue.TryEnqueue(() =>
                {
                    if (bar is not null) bar.IsIndeterminate = indeterminate;
                    hint.Text = text;
                }));
            onDone(result.Url);
            hint.Text = result.OrphanMinutes > 0
                ? $"已上传，请在 {result.OrphanMinutes} 分钟内完成提交，否则会被自动清理。"
                : "已上传。";
        }
        catch (Services.OssUploadException ex)
        {
            hint.Text = DescribeUploadError(ex);
        }
        catch (Exception ex)
        {
            hint.Text = "上传失败：" + ex.Message;
        }
        finally
        {
            if (bar is not null)
            {
                bar.Visibility = Visibility.Collapsed;
                bar.IsIndeterminate = false;
            }
            button.IsEnabled = true;
        }
    }

    /// <summary>上传失败的本地化说法（服务端的英文/XML 原始报错不适合直接甩给用户）。</summary>
    private static string DescribeUploadError(Services.OssUploadException ex) => ex.Code switch
    {
        Services.OssUploadErrorCode.TooLarge =>
            $"文件超过上限（{HumanSize(Services.OssUpload.MaxBytes)}），请改填官网或 GitHub Releases 直链。",
        Services.OssUploadErrorCode.SignFailed => "站点没有接受这次上传：" + ex.Message,
        Services.OssUploadErrorCode.Unreachable => "连不上提交服务，请检查网络后重试。",
        Services.OssUploadErrorCode.Network => "传输中断，请检查网络后重试。",
        Services.OssUploadErrorCode.Aborted => "已取消上传。",
        _ => "站点拒绝了这次上传：" + ex.Message,
    };

    /// <summary>弹系统选文件框（unpackaged 应用必须先把它跟窗口关联起来）。</summary>
    private static async Task<StorageFile?> PickFileAsync(
        string commitText,
        IReadOnlyList<string> filters,
        PickerLocationId start = PickerLocationId.Downloads)
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = start,
            CommitButtonText = commitText,
        };
        foreach (var filter in filters) picker.FileTypeFilter.Add(filter);

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        return await picker.PickSingleFileAsync();
    }

    private static string HumanSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / 1073741824.0:0.##} GB",
        >= 1L << 20 => $"{bytes / 1048576.0:0.#} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0.#} KB",
        _ => bytes + " B",
    };

    // ══════════ 从 GitHub 一键读取 ══════════
    private readonly Dictionary<string, string> _lastFilled = new();
    private string _lastDownloadUrls = "";
    private bool _importing;

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;

        ImportErrorBar.IsOpen = false;
        ImportOkBar.IsOpen = false;
        ImportReport.Visibility = Visibility.Collapsed;

        if (RepoBox.Text.Trim().Length == 0)
        {
            ImportErrorBar.Message = "仓库地址为必填项，例如 github.com/owner/repo。";
            ImportErrorBar.IsOpen = true;
            return;
        }

        _importing = true;
        ImportButton.IsEnabled = false;
        ImportButton.Content = "正在读取";

        try
        {
            var result = await Services.GithubImport.FetchAsync(RepoBox.Text, PrereleaseBox.IsChecked == true, 12);
            ApplyImport(result);
        }
        catch (Services.GithubImportException exception)
        {
            ImportErrorBar.Message = exception.Kind switch
            {
                Services.GithubImportErrorKind.Invalid => "无法识别该仓库地址，需使用 github.com/owner/repo 形式。",
                Services.GithubImportErrorKind.NotFound => "未找到该仓库（可能为私有仓库或地址有误）。",
                Services.GithubImportErrorKind.RateLimit => "GitHub 接口调用次数已达上限（未登录时每小时 60 次，按网络出口共享），可稍后重试。",
                _ => "读取失败：" + exception.Message,
            };
            ImportErrorBar.IsOpen = true;
        }
        catch (Exception exception)
        {
            ImportErrorBar.Message = "读取失败：" + exception.Message;
            ImportErrorBar.IsOpen = true;
        }
        finally
        {
            _importing = false;
            ImportButton.IsEnabled = true;
            ImportButton.Content = "读取";
        }
    }

    private void ApplyImport(Services.GithubImportResult result)
    {
        var repo = result.Repo;
        var release = result.Release;
        var overwrite = OverwriteBox.IsChecked == true;

        var filled = new List<string>();
        var kept = new List<string>();
        var warnings = new List<string>();

        void Put(string label, string current, string value, Action<string> assign)
        {
            var next = (value ?? "").Trim();
            if (next.Length == 0) return;
            var shown = (current ?? "").Trim();
            if (shown == next)
            {
                _lastFilled[label] = next;
                kept.Add(label);
                return;
            }
            var editedByUser = shown.Length > 0
                               && (!_lastFilled.TryGetValue(label, out var last) || last != shown);
            if (editedByUser && !overwrite)
            {
                kept.Add(label);
                return;
            }
            assign(next);
            _lastFilled[label] = next;
            filled.Add(label);
        }

        // ── 软件 ID：由仓库名生成，跟站内已有软件撞车就自动加序号 ──
        var takenIds = App.Content.Apps.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var suggestedId = Services.GithubImport.RepoToId(repo.Repo);
        if (suggestedId.Length > 0 && takenIds.Contains(suggestedId))
        {
            var suffix = 2;
            while (takenIds.Contains($"{suggestedId}-{suffix}") && suffix < 100) suffix++;
            var corrected = $"{suggestedId}-{suffix}";
            warnings.Add($"站内已存在 id 为 {suggestedId} 的软件，已自动改为 {corrected}。");
            suggestedId = corrected;
        }
        Put("软件 ID", IdBox.Text, suggestedId, text => IdBox.Text = text);
        if (IdBox.Text.Trim().Length > 0 && takenIds.Contains(IdBox.Text.Trim()))
            warnings.Add($"站内已存在 id 为 {IdBox.Text.Trim()} 的软件，直接提交会产生冲突，建议更换。");

        // ── 文本字段 ──
        Put("软件名称", NameBox.Text, repo.Repo, text => NameBox.Text = text);
        Put("一句话简介", TaglineBox.Text, Services.GithubImport.ToTagline(repo.Description), text => TaglineBox.Text = text);
        Put("详细介绍", DescBox.Text, repo.Description, text => DescBox.Text = text);
        Put("版本号", VersionBox.Text, release?.TagName ?? "", text => VersionBox.Text = text);
        Put("系统限制", SystemBox.Text, result.System, text => SystemBox.Text = text);

        // 适用系统：GuessSystem 的输出形如 "Windows / macOS / Linux"，按分隔符拆开自动勾上，
        // 省得用户导入完还得自己再点一遍；识别不出任何平台就保持不动（留给用户手选）。
        var detectedPlatforms = result.System
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (detectedPlatforms.Count > 0)
        {
            foreach (var box in PlatformChecks.Children.OfType<CheckBox>())
            {
                if (box.Content is string platformName && detectedPlatforms.Contains(platformName))
                    box.IsChecked = true;
            }
        }

        Put("官网地址", WebsiteBox.Text, repo.Homepage, text => WebsiteBox.Text = text);
        Put("GitHub 仓库", GithubBox.Text, repo.HtmlUrl, text => GithubBox.Text = text);

        // ── 开发者与开源协议（2026-11-08 补，与网页版 submit.author / submit.license 同口径）──
        // 协议：接口给的是 SPDX 标识（如 MIT / GPL-3.0），比用户手填准确，直接回填。
        Put("开源协议", LicenseBox.Text, repo.License, text => LicenseBox.Text = text);
        // 开发者：GitHub 接口没有「作者」这个概念，只能拿仓库所有者顶。fork 出来的仓库这里
        // 会是 fork 者本人，所以填上之后要明说一句让人核对，⛔ 不能当成已经核实过。
        Put("开发者", AuthorBox.Text, repo.Owner, text => AuthorBox.Text = text);
        if (filled.Contains("开发者"))
            warnings.Add($"开发者已按仓库所有者填为 {repo.Owner}，若实际作者不同请手动修改。");

        if (repo.Homepage.Contains("apps.microsoft.com"))
            Put("应用商店地址", StoreBox.Text, repo.Homepage, text => StoreBox.Text = text);
        // 用的是预发布版：写一条提示条，详情页会在下载区上方提示
        if (result.Facts.UsedPrerelease && release is not null)
            Put("提示条", NoticeBox.Text, $"当前提交的为预发布版本（{release.TagName}），稳定版需等待正式发布。", text => NoticeBox.Text = text);

        // ── 图标：接口拿不到软件图标，先用仓库所有者的头像顶上 ──
        var icon = IconBox.Text.Trim();
        if (repo.OwnerAvatar.Length > 0 && icon != repo.OwnerAvatar
            && (icon.Length == 0 || _lastFilled.GetValueOrDefault("图标") == icon || overwrite))
        {
            IconBox.Text = repo.OwnerAvatar;
            _lastFilled["图标"] = repo.OwnerAvatar;
            filled.Add("图标");
            warnings.Add($"GitHub 接口无法获取软件图标，暂以仓库所有者（{repo.Owner}）的头像替代，需更换为官方图标。");
        }
        else if (icon.Length > 0)
        {
            kept.Add("图标");
        }

        // ── 下载项 ──
        var currentUrls = string.Join("\n", _downloads.Select(item => item.Url.Trim()).Where(url => url.Length > 0));
        var downloadsEditedByUser = currentUrls.Length > 0 && currentUrls != _lastDownloadUrls;
        var hashByUrl = new Dictionary<string, string>();
        foreach (var item in _downloads)
        {
            var url = item.Url.Trim();
            if (url.Length > 0 && item.Hash.Trim().Length > 0 && !hashByUrl.ContainsKey(url))
                hashByUrl[url] = item.Hash.Trim();
        }

        if (result.Downloads.Count > 0)
        {
            if (downloadsEditedByUser && !overwrite)
            {
                kept.Add("下载项");
                warnings.Add("下载项检测为手动填写，已保留原内容；如需使用读取到的链接，需勾选「覆盖已填写的内容」后重新读取。");
            }
            else
            {
                SetDownloads(result.Downloads.Select(item => (
                    Platform: item.Platform,
                    Note: item.Note,
                    Size: item.Size,
                    Url: item.Url,
                    Hash: hashByUrl.GetValueOrDefault(item.Url.Trim(), "")
                )).ToList());
                filled.Add($"下载项（{result.Downloads.Count}）");
            }
        }
        else if (!result.Facts.ReleaseFailed)
        {
            var url = release?.HtmlUrl ?? (repo.HtmlUrl + "/releases/latest");
            if (downloadsEditedByUser && !overwrite)
            {
                kept.Add("下载项");
            }
            else
            {
                SetDownloads(new List<(string, string, string, string, string)>
                {
                    ("最新版（网页）", "仓库无可直接下载的安装包，打开后为 Release 页面", "网页", url, ""),
                });
                filled.Add("下载项");
            }
        }

        // ── 需注意的地方 ──
        if (result.Facts.ReleaseFailed) warnings.Add("无法读取该仓库的版本信息（接口限流或网络异常），已填入仓库信息，版本号与安装包需手动补充。");
        if (result.Facts.NoRelease) warnings.Add("该仓库尚未发布任何 Release，版本号与安装包需手动填写。");
        if (result.Facts.NoAsset) warnings.Add("该 Release 中没有可下载的安装包（可能仅含源码包），需手动填写下载直链。");
        if (result.Facts.AssetSkipped > 0) warnings.Add($"已自动跳过 {result.Facts.AssetSkipped} 个非安装包文件（校验文件、调试符号、源码包等）。");
        if (result.Facts.Truncated) warnings.Add($"安装包数量较多，仅填入前 {result.Downloads.Count} 个。");
        if (result.Facts.UsedPrerelease && release is not null) warnings.Add($"当前使用预发布版本 {release.TagName}。");
        if (result.Facts.NewerPrereleaseTag.Length > 0) warnings.Add($"存在更新的预发布版 {result.Facts.NewerPrereleaseTag}。如需获取，需勾选「优先取最新预发布版」后重新读取。");
        if (repo.Archived) warnings.Add("该仓库已归档（不再维护），建议确认是否仍需收录。");

        // 地址栏统一成规范写法，方便核对
        RepoBox.Text = repo.HtmlUrl;

        var summary = $"已读取 {repo.FullName}：最新版本 {(release?.TagName.Length > 0 ? release.TagName : "—")}，"
                      + $"共 {result.Downloads.Count} 个安装包（来源：{result.Via}）"
                      + (repo.License.Length > 0 ? $"，许可证 {repo.License}" : "");
        ImportOkBar.Message = summary;
        ImportOkBar.IsOpen = true;

        BuildImportReport(filled, kept, warnings);
    }

    private void BuildImportReport(List<string> filled, List<string> kept, List<string> warnings)
    {
        ImportReportHost.Children.Clear();
        if (filled.Count == 0 && kept.Count == 0 && warnings.Count == 0)
        {
            ImportReport.Visibility = Visibility.Collapsed;
            return;
        }

        void Line(string label, string value, Brush? color = null)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, Opacity = 0.65 });
            var text = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            if (color is not null) text.Foreground = color;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            ImportReportHost.Children.Add(row);
        }

        if (filled.Count > 0) Line("已填", string.Join("、", filled));
        if (kept.Count > 0) Line("已保留", string.Join("、", kept));
        if (warnings.Count > 0)
        {
            Line("需注意", string.Join("\n", warnings.Select(text => "· " + text)),
                Res("SystemFillColorCautionBrush"));
        }
        ImportReport.Visibility = Visibility.Visible;
    }

    /// <summary>整段重建下载项（一键读取 / 恢复草稿都用它）。</summary>
    private void SetDownloads(List<(string Platform, string Note, string Size, string Url, string Hash)> items)
    {
        _downloads.Clear();
        _fields.Clear();
        _cards.Clear();
        _titles.Clear();
        DownloadsHost.Children.Clear();

        foreach (var item in items)
        {
            AddDownload();
            var draft = _downloads[^1];
            draft.Platform = item.Platform;
            draft.Note = item.Note;
            draft.Size = item.Size;
            draft.Url = item.Url;
            draft.Hash = item.Hash;
            FillCard(_fields[^1], draft);
        }
        if (_downloads.Count == 0) AddDownload();
        _lastDownloadUrls = string.Join("\n", _downloads.Select(item => item.Url.Trim()));
    }

    // ══════════ 组装 payload ══════════
    private static string NormalizeHash(string raw)
    {
        var text = (raw ?? "").Trim();
        text = Regex.Replace(text, @"^(md5|sha-?1|sha-?224|sha-?256|sha-?384|sha-?512)\s*[:=]?\s*", "",
            RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "^0x", "", RegexOptions.IgnoreCase);
        return Regex.Replace(text, @"[\s:]", "");
    }

    private static bool IsHashLike(string value)
        => Regex.IsMatch(value, "^[0-9a-fA-F]+$") && HashLengths.Contains(value.Length);

    private Dictionary<string, object?> BuildPayload()
    {
        var downloads = _downloads
            .Where(item => item.Url.Trim().Length > 0)
            .Select(item =>
            {
                var entry = new Dictionary<string, object?>
                {
                    ["platform"] = item.Platform.Trim(),
                    ["note"] = item.Note.Trim(),
                    ["size"] = item.Size.Trim(),
                    ["url"] = item.Url.Trim(),
                };
                var hash = NormalizeHash(item.Hash);
                if (hash.Length > 0) entry["hash"] = hash;
                // 下载方式：用户显式选了才写 kind，选「自动识别」就交给详情页按链接推断
                // —— 与网页端提交页同一口径（SubmitPage.vue：if (kind) entry.kind = kind）
                if (item.Kind.Length > 0) entry["kind"] = item.Kind;
                return entry;
            })
            .ToList();

        var payload = new Dictionary<string, object?>
        {
            ["id"] = IdBox.Text.Trim(),
            ["name"] = NameBox.Text.Trim(),
            ["icon"] = IconBox.Text.Trim(),
            ["category"] = (CategoryCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "",
            ["tagline"] = TaglineBox.Text.Trim(),
            ["description"] = DescBox.Text.Trim(),
            ["version"] = VersionBox.Text.Trim(),
            ["size"] = SizeBox.Text.Trim(),
            ["system"] = SystemBox.Text.Trim(),
            // 列表页的系统筛选只认这个字段（网页端 HomePage.vue 的 app.platforms）；
            // system 那行只是展示文字，缺了不影响筛选、留着给详情页看
            ["platforms"] = SelectedPlatforms(),
            ["website"] = WebsiteBox.Text.Trim(),
            ["github"] = GithubBox.Text.Trim(),
            // 选填，详情页「详细信息」里有值才显示这两行（与网页版提交字段同名同义）
            ["author"] = AuthorBox.Text.Trim(),
            ["license"] = LicenseBox.Text.Trim(),
            ["notice"] = NoticeBox.Text.Trim(),
            ["store"] = StoreBox.Text.Trim(),
            ["downloads"] = downloads,
            // 下划线开头 = 只给审核工单看的元数据，合并时会被剥掉，不会发布到站点
            // 联系方式本地用 age 公钥加密后再提交，只传密文（私钥仅开发者持有，不在客户端）
            ["_联系方式"] = EncryptContact(),
        };

        var sortText = SortBox.Text.Trim();
        if (sortText.Length > 0 && long.TryParse(sortText, out var sort)) payload["sort"] = sort;

        return payload;
    }

    /// <summary>联系方式字段：本地加密成 ASCII armor 密文；留空或加密失败返回空串，由必填校验兜底。</summary>
    private string EncryptContact()
    {
        var contact = ContactBox.Text.Trim();
        if (contact.Length == 0) return "";
        try { return Services.AgeEncryption.EncryptToArmor(contact); }
        catch { return ""; } // 公钥是编译期常量、已随实现验证，失败视同未填，走必填提示
    }

    /// <summary>必填校验 + 校验值格式检查；返回要显示的错误，null 表示没问题。</summary>
    private string? Validate(Dictionary<string, object?> payload)
    {
        // 适用系统单独判：它是列表页系统筛选的唯一依据，缺了这条软件在任何平台下都查不到，
        // 比其他必填项更值得给一句明确的提示（而不是混在「必填项未填完」里）
        if (((List<string>)payload["platforms"]!).Count == 0)
            return "请在「适用系统」里至少勾选一项。";

        var missing = ((string?)payload["id"] ?? "").Length == 0
                      || ((string?)payload["name"] ?? "").Length == 0
                      || ((string?)payload["category"] ?? "").Length == 0
                      || ((string?)payload["tagline"] ?? "").Length == 0
                      || ((string?)payload["description"] ?? "").Length == 0
                      || ((string?)payload["_联系方式"] ?? "").Length == 0
                      || ((List<Dictionary<string, object?>>)payload["downloads"]!).Count == 0;
        if (missing) return "带 * 的必填项尚未填写完整（至少需一条下载直链）。";

        var downloads = (List<Dictionary<string, object?>>)payload["downloads"]!;
        for (var i = 0; i < downloads.Count; i++)
        {
            if (downloads[i].TryGetValue("hash", out var hash) && hash is string text && !IsHashLike(text))
                return $"第 {i + 1} 个下载项的校验值格式不正确：需为纯十六进制，位数需匹配一种算法（32/40/56/64/96/128）。";
        }
        return null;
    }

    // ══════════ 提交 ══════════
    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var payload = BuildPayload();
        var error = Validate(payload);
        if (error is not null)
        {
            ShowResult(false, "无法提交", error);
            return;
        }

        _busy = true;
        SetBusy(true);
        ShowResult(false, "", "");
        FallbackPanel.Visibility = Visibility.Collapsed;
        Toast.Text = "";

        try
        {
            var (reply, endpoint) = await PostAsync(payload);
            if (reply is null)
            {
                // 所有入口都不通：存草稿 + 给兜底面板
                SaveDraft(payload);
                _pending = payload;
                RefreshDraftButton();
                ShowResult(false, "提交失败", "无法连接提交服务（网络或地区限制）。内容已保存于本机，可重试或使用下方的备用方式。");
                FallbackPanel.Visibility = Visibility.Visible;
                return;
            }

            if (endpoint is not null) RememberEndpoint(endpoint);

            if (reply.Value.Success)
            {
                ClearDraft();
                _pending = null;
                RefreshDraftButton();
                ShowResult(true, "已提交", string.IsNullOrWhiteSpace(reply.Value.Message)
                    ? "提交成功，审核通过后上架。"
                    : reply.Value.Message!);
            }
            else
            {
                ShowResult(false, "提交未通过校验", reply.Value.Error ?? "服务端未接受该内容，检查后可重试。");
            }
        }
        catch (Exception ex)
        {
            ShowResult(false, "提交失败", "发生意外错误：" + ex.Message);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        SubmitButton.IsEnabled = !busy;
        SubmitButton.Content = busy ? "正在提交" : "提交";
        FallbackRetryButton.IsEnabled = !busy;
        FallbackRetryButton.Content = busy ? "正在提交" : "重试";
    }

    private void ShowResult(bool ok, string title, string message)
    {
        if (title.Length == 0)
        {
            ResultBar.IsOpen = false;
            return;
        }
        ResultBar.Severity = ok ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        ResultBar.Title = title;
        ResultBar.Message = message;
        ResultBar.IsOpen = true;
    }

    private readonly record struct Reply(bool Success, string? Message, string? Error);

    /// <summary>按顺序试每个入口，返回第一个"确实是提交接口"的响应；全不通返回 (null, null)。</summary>
    private async Task<(Reply? reply, string? endpoint)> PostAsync(Dictionary<string, object?> payload)
    {
        foreach (var baseUrl in OrderedEndpoints())
        {
            try
            {
                using var cts = new CancellationTokenSource(SubmitTimeoutMs);
                using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                using var response = await Http.PostAsync(baseUrl + "/api/submit", content, cts.Token);
                var text = await response.Content.ReadAsStringAsync(cts.Token);

                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var hasSuccess = root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;
                var hasError = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String;
                if (!hasSuccess && !hasError) continue;   // 不是提交接口的响应（回源还没生效时会返回 nginx 错误页）

                var message = root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString() : null;
                return (new Reply(hasSuccess, message, hasError ? err.GetString() : null), baseUrl);
            }
            catch
            {
                // 连不上 / 超时 / 响应不是 JSON → 换下一个入口
            }
        }
        return (null, null);
    }

    private static List<string> OrderedEndpoints() => Services.SubmitEndpoint.Ordered();

    private static void RememberEndpoint(string baseUrl) => Services.SubmitEndpoint.Remember(baseUrl);

    // ══════════ 本机草稿（提交失败后不丢内容） ══════════
    private static void SaveDraft(Dictionary<string, object?> payload)
    {
        try
        {
            System.IO.Directory.CreateDirectory(DataDir);
            System.IO.File.WriteAllText(DraftFile, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 写不进去就算了 */ }
    }

    private static Dictionary<string, object?>? LoadDraft()
    {
        try
        {
            if (!System.IO.File.Exists(DraftFile)) return null;
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(System.IO.File.ReadAllText(DraftFile));
        }
        catch { return null; }
    }

    private static void ClearDraft()
    {
        try { if (System.IO.File.Exists(DraftFile)) System.IO.File.Delete(DraftFile); }
        catch { /* 忽略 */ }
    }

    private void RefreshDraftButton()
        => RestoreDraftButton.Visibility = LoadDraft() is null ? Visibility.Collapsed : Visibility.Visible;

    private void RestoreDraft_Click(object sender, RoutedEventArgs e)
    {
        var draft = LoadDraft();
        if (draft is null) { RefreshDraftButton(); return; }

        string Text(string key) => draft.TryGetValue(key, out var value) && value is not null ? value.ToString() ?? "" : "";

        IdBox.Text = Text("id");
        NameBox.Text = Text("name");
        IconBox.Text = Text("icon");
        TaglineBox.Text = Text("tagline");
        DescBox.Text = Text("description");
        // 联系方式已加密提交，本地无法解密回填；旧版明文草稿仍按原样恢复
        var contact = Text("_联系方式");
        ContactBox.Text = contact.StartsWith("-----BEGIN AGE", StringComparison.Ordinal) ? "" : contact;
        VersionBox.Text = Text("version");
        SizeBox.Text = Text("size");
        SystemBox.Text = Text("system");

        // 适用系统：草稿里存的是 platforms 数组。老草稿没有这个字段 → 保持全不勾，
        // 与「没填过」等价（用户恢复草稿后会看到系统那一栏是空的，得自己补勾）。
        if (draft.TryGetValue("platforms", out var platsValue) && platsValue is JsonElement plats
            && plats.ValueKind == JsonValueKind.Array)
        {
            var keys = plats.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString() ?? "")
                .ToHashSet();

            foreach (var box in PlatformChecks.Children.OfType<CheckBox>())
                box.IsChecked = keys.Contains(box.Tag as string ?? "");
        }
        WebsiteBox.Text = Text("website");
        GithubBox.Text = Text("github");
        // 老草稿没有这两个字段 → 恢复成空白，与「没填过」等价
        AuthorBox.Text = Text("author");
        LicenseBox.Text = Text("license");
        NoticeBox.Text = Text("notice");
        StoreBox.Text = Text("store");
        SortBox.Text = Text("sort");

        var categoryKey = Text("category");
        for (var i = 0; i < CategoryCombo.Items.Count; i++)
            if (CategoryCombo.Items[i] is ComboBoxItem item && (item.Tag as string) == categoryKey)
                CategoryCombo.SelectedIndex = i;

        // 下载项整段重建
        _downloads.Clear();
        _fields.Clear();
        _cards.Clear();
        _titles.Clear();
        DownloadsHost.Children.Clear();

        if (draft.TryGetValue("downloads", out var value) && value is JsonElement downloads && downloads.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in downloads.EnumerateArray())
            {
                AddDownload();
                var item = _downloads[^1];
                item.Platform = JsonText(element, "platform");
                item.Size = JsonText(element, "size");
                item.Note = JsonText(element, "note");
                item.Url = JsonText(element, "url");
                item.Hash = JsonText(element, "hash");
                // 下载方式：草稿里没写 kind 就是「自动识别」（下拉回到未选状态，显示占位文案）
                item.Kind = JsonText(element, "kind");
                FillCard(_fields[^1], item);
            }
        }
        if (_downloads.Count == 0) AddDownload();

        FallbackPanel.Visibility = Visibility.Collapsed;
        _pending = null;
        ShowResult(true, "已恢复", "上次未提交成功的内容已填回表单，检查后可再次提交。");
    }

    private static string JsonText(JsonElement element, string key)
        => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>把下载项的值写回界面（恢复草稿 / 一键读取都用它）。</summary>
    private static void FillCard(DownloadFields fields, DownloadDraft draft)
    {
        fields.Platform.Text = draft.Platform;
        fields.Size.Text = draft.Size;
        fields.Note.Text = draft.Note;
        fields.Url.Text = draft.Url;
        fields.Hash.Text = draft.Hash;
        // 下载方式：空串（自动识别）落在 -1，下拉显示占位文案 —— 与网页端同一个观感
        fields.Kind.SelectedIndex = KindIndexOf(draft.Kind);
        // 本站上传回填的 `oss://` 键是服务端生成的，锁住别让人改坏
        fields.Url.IsReadOnly = draft.Url.Trim().StartsWith("oss://", StringComparison.OrdinalIgnoreCase);
    }

    // ══════════ 兜底：下载 / 复制 / 去 GitHub ══════════
    private static (string Name, string Text)? BuildSubmissionFile(Dictionary<string, object?>? data)
    {
        if (data is null) return null;
        var id = data.TryGetValue("id", out var value) ? value?.ToString() ?? "submission" : "submission";
        if (id.Trim().Length == 0) id = "submission";
        id = id.Trim();

        var now = DateTime.Now;
        var time = now.ToString("yyyy-MM-dd HH:mm:ss");
        var body = new Dictionary<string, object?>(data)
        {
            ["_提交时间"] = time,
            ["_原始ID冲突"] = App.Content.Apps.Any(app => app.Id == id) ? true : null,
        };
        var fileName = $"{id}-{now:yyyyMMdd-HHmmss}.json";
        return (fileName, JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true }));
    }

    private async void DownloadSubmission_Click(object sender, RoutedEventArgs e)
    {
        var file = BuildSubmissionFile(_pending ?? LoadDraft());
        if (file is null) { Toast.Text = "无可导出的内容"; return; }
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = file.Value.Name };
            picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var target = await picker.PickSaveFileAsync();
            if (target is null) return;
            await Windows.Storage.FileIO.WriteTextAsync(target, file.Value.Text);
            Toast.Text = "提交文件已保存：" + target.Path;
        }
        catch (Exception ex)
        {
            Toast.Text = "保存失败：" + ex.Message;
        }
    }

    private void CopySubmission_Click(object sender, RoutedEventArgs e)
    {
        var file = BuildSubmissionFile(_pending ?? LoadDraft());
        if (file is null) { Toast.Text = "无可复制的内容"; return; }
        try
        {
            var package = new DataPackage();
            package.SetText(file.Value.Text);
            Clipboard.SetContent(package);
            Toast.Text = "已复制提交 JSON";
        }
        catch (Exception ex)
        {
            Toast.Text = "复制失败：" + ex.Message;
        }
    }

    private async void OpenGithubSubmit_Click(object sender, RoutedEventArgs e)
    {
        var file = BuildSubmissionFile(_pending ?? LoadDraft());
        var url = file is null
            ? RepoNewFileUrl
            : $"{RepoNewFileUrl}?filename={Uri.EscapeDataString(file.Value.Name)}";
        try { await Launcher.LaunchUriAsync(new Uri(url)); }
        catch (Exception ex) { Toast.Text = "无法打开浏览器：" + ex.Message; }
    }
}
