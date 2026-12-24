using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Desktop.Data;

/// <summary>一条下载项（对应 app JSON 里 downloads[] 的元素）。</summary>
public sealed class DownloadItem
{
    public string Platform { get; set; } = "";
    public string Note { get; set; } = "";
    public string Size { get; set; } = "";
    public string Url { get; set; } = "";
    public string Hash { get; set; } = "";

    /// <summary>数据里显式声明的落地方式（app JSON 的 downloads[].kind，可省）。</summary>
    public string DeclaredKind { get; set; } = "";

    /// <summary>这条链接的落地方式（判定见 <see cref="DownloadLinkKind"/>，与站点同源）。</summary>
    public DownloadKind Kind => DownloadLinkKind.Of(Url, DeclaredKind);

    /// <summary>
    /// 主按钮文案：能直接下载的才写「下载」，只能跳转的把去处写清楚。
    /// 与站点 文字设置.ts 的 detail.download / detail.open-page / detail.open-netdisk 一一对应。
    /// </summary>
    public string ActionText => Kind switch
    {
        DownloadKind.Netdisk => "前往网盘",
        DownloadKind.Page => "前往官网",
        _ => "下载",
    };

    /// <summary>
    /// 跳转项的一句说明（对应站点 detail.hint-page / detail.hint-netdisk）；
    /// 能直接下载的返回空串，界面上整行收起，不占位。
    /// </summary>
    public string KindHint => Kind switch
    {
        DownloadKind.Netdisk => "该链接为第三方网盘分享页，将跳转至网盘获取安装包",
        DownloadKind.Page => "该软件仅提供官方下载页，将跳转至官网获取安装包",
        _ => "",
    };

    public Microsoft.UI.Xaml.Visibility KindHintVisibility =>
        KindHint.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>平台旁边的小字（备注 / 体积），都没填就返回空串。</summary>
    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Note)) parts.Add(Note);
            if (!string.IsNullOrWhiteSpace(Size)) parts.Add(Size);
            return string.Join(" · ", parts);
        }
    }

    public bool HasUrl => !string.IsNullOrWhiteSpace(Url);
    public bool HasHash => !string.IsNullOrWhiteSpace(Hash);

    /// <summary>校验值只显示首尾几位（完整值在按钮上点击复制）。</summary>
    public string HashShort => Hash.Length > 16 ? Hash[..8] + "…" + Hash[^6..] : Hash;

    private static readonly Dictionary<int, string> HashAlgorithms = new()
    {
        [32] = "MD5",
        [40] = "SHA-1",
        [56] = "SHA-224",
        [64] = "SHA-256",
        [96] = "SHA-384",
        [128] = "SHA-512",
    };

    /// <summary>按长度推断算法名（站点同款规则）。</summary>
    public string HashAlgorithmName =>
        HashAlgorithms.TryGetValue(Hash.Length, out var name) ? name : "校验值";

    /// <summary>校验值那一行按钮上的字：算法 + 首尾 + 复制。</summary>
    public string HashChipText => HasHash ? $"{HashAlgorithmName} {HashShort}   复制" : "";

    public Microsoft.UI.Xaml.Visibility HashVisibility =>
        HasHash ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>GitHub 直链才给「加速下载」入口（跳转类不给 —— 加速一个网页没有意义）。</summary>
    public Microsoft.UI.Xaml.Visibility MirrorVisibility =>
        Kind == DownloadKind.File && Core.GithubMirror.IsMirrorableUrl(Url)
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>
    /// 能直链下载的用可拆分的按钮（右边那半是「下载到其他文件夹…」）；网盘 / 官网只能跳转，
    /// 给一颗普通按钮 —— 跳转项底下挂一个"存到哪儿"的菜单是没有意义的（2026-11-01）。
    /// </summary>
    public Microsoft.UI.Xaml.Visibility FileActionVisibility =>
        Kind == DownloadKind.File ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>上一条的反面：跳转类走这颗普通按钮。</summary>
    public Microsoft.UI.Xaml.Visibility JumpActionVisibility =>
        Kind == DownloadKind.File ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
}

/// <summary>一个软件（字段与站点 data/index.ts 的 PICK 白名单一致）。</summary>
public sealed class SoftwareApp : System.ComponentModel.INotifyPropertyChanged
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";

    /// <summary>规范镜像地址（自带内容哈希，通常是自有可达域名）。主图标地址取不到时用它兜底（2026-12-24）。</summary>
    public string IconMirror { get; set; } = "";

    public string Category { get; set; } = "";
    public string Tagline { get; set; } = "";
    public string Description { get; set; } = "";
    public string Version { get; set; } = "";
    public string Size { get; set; } = "";
    public string System { get; set; } = "";

    /// <summary>
    /// 适用的操作系统 key 列表（数据里 <c>platforms[]</c>，取值为 软件数据/platforms.json 的顶层 key：
    /// windows / macos / linux / android / ios / web）。
    ///
    /// ⚠️ 和 <see cref="System"/> 是两回事，别合并：System 是给人看的自由文字（「Windows XP+」「Android 8.0+」），
    /// platforms 是给筛选用的机器值。桌面版原来只读了 System，所以「按系统筛选」一直做不了
    /// （2026-10-24 对齐网页版 HomePage.vue 的 platformItems 才补上）。
    /// </summary>
    public List<string> Platforms { get; set; } = new();

    /// <summary>这条软件是否适配某个平台 key（空 key = 全部系统，恒真）。</summary>
    public bool SupportsPlatform(string key) => key.Length == 0 || Platforms.Contains(key);

    public string Website { get; set; } = "";
    public string Github { get; set; } = "";

    /// <summary>
    /// 开发者名称（可选，2026-11-01 加）：个人或团队。投稿时由提交者填，详情页有值才显示。
    /// 主要给用户自制软件用 —— 官方软件顺着 Github / Website 就能找到作者，不必重复一遍。
    /// </summary>
    public string Author { get; set; } = "";

    /// <summary>
    /// 开源协议（可选，2026-11-01 加）：SPDX 标识或协议全名，如 MIT / GPL-3.0。
    /// 不开源的软件留空，界面不显示这一行（⛔ 不要填「未标注」之类的占位）。
    /// </summary>
    public string License { get; set; } = "";

    public string Notice { get; set; } = "";
    public string Store { get; set; } = "";

    /// <summary>本站托管的预览图地址（最多 5 张，形如 /api/preview?k=…）。</summary>
    public List<string> Previews { get; set; } = new();

    public List<DownloadItem> Downloads { get; set; } = new();

    /// <summary>
    /// 有没有存在本站对象存储里的文件（下载地址以 <c>oss://</c> 开头）。
    ///
    /// <para>
    /// 这是唯一一种「文件真的在咱们机器上」的分发方式，其余全是官方直链或网盘跳转。
    /// 有它就要在详情页说明来源：文件是投稿者自己传的，不是官方渠道 —— 出问题时用户
    /// 能判断该找谁，而不是回头找下载站。
    /// </para>
    /// </summary>
    public bool HasOssDownload =>
        Downloads.Any(d => d.Url.StartsWith("oss://", StringComparison.OrdinalIgnoreCase));

    /// <summary>卡片副标题：有版本号显示版本，否则显示一句话简介。</summary>
    public string CardSubtitle => Version.Length > 0 ? "v" + Version : Tagline;

    /// <summary>
    /// 短简介（详情页右栏「推荐应用」用）：优先 Tagline，其次 Description，最后退分类名。
    /// ⚠️ 数据里 Description 可能很长，界面要自己限行数（MaxLines）。
    /// </summary>
    public string IntroText =>
        !string.IsNullOrWhiteSpace(Tagline) ? Tagline.Trim()
        : !string.IsNullOrWhiteSpace(Description) ? Description.Trim()
        : CategoryDisplay;

    /// <summary>分类显示名（载入内容后由 ContentStore 填，界面当徽标用）。</summary>
    public string CategoryDisplay { get; set; } = "";

    /// <summary>
    /// 卡片上的版本小字：数字开头才补个 v（数据里既有「3.5.2」也有「v0.9.0」「跟随官网」
    /// 「上次更新日期 2026/8/7」这类写法，不能无脑加前缀，否则会出「v上次更新日期」）。
    /// </summary>
    public string VersionText =>
        Version.Length == 0 ? "" : char.IsDigit(Version[0]) ? "v" + Version : Version;

    /// <summary>磁贴卡的一行小字：分类 · 版本 · 体积 · 系统（有哪个写哪个）。</summary>
    public string MetaText => Join(CategoryDisplay, VersionText, Size, System);

    /// <summary>紧凑卡的一行小字：版本 · 体积。</summary>
    public string CompactMeta => Join(VersionText, Size);

    private static string Join(params string[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

    private Microsoft.UI.Xaml.Media.ImageSource? _icon;
    private bool _iconResolved;
    private bool _iconLoaded;
    private bool _iconLocalFromCache;
    private bool _localEvicted;

    /// <summary>没有可用图标时占位用的首字符（首个字母、数字或汉字；取不到时用「?」）。</summary>
    public string PlaceholderText
    {
        get
        {
            foreach (var ch in Name ?? "")
            {
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            }
            return "?";
        }
    }

    /// <summary>远端源优先用镜像地址（自有可达域名），没有镜像再用原地址。</summary>
    private string RemoteIconSourceUrl =>
        !string.IsNullOrWhiteSpace(IconMirror) && IconMirror.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? IconMirror
            : Icon;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) =>
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

    /// <summary>
    /// 占位字形（购物袋）的显隐：**没图 / 正在下载 / 下载失败都显示**，只有图片真的加载成功才收掉。
    /// ⚠️ 必须由属性 + 通知驱动（而不是光靠 Image 元素事件）：GridView 会回收容器，
    /// 复用到一个"没有图标"的软件时，之前被藏掉的字形不会自己回来 → 卡片就空一块。
    /// </summary>
    public Microsoft.UI.Xaml.Visibility IconPlaceholder =>
        _iconLoaded ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    /// <summary>卡片图标。优先用本地缓存（file://，零网络、秒开）；没缓存才联网，并后台落盘供下次直接用。</summary>
    public Microsoft.UI.Xaml.Media.ImageSource? IconImage
    {
        get
        {
            if (_iconResolved) return _icon;
            _iconResolved = true;
            try
            {
                if (string.IsNullOrWhiteSpace(Icon)) return null;

                // data URI 图标：不走缓存，直接解码字节（数据里偶有直接内嵌 base64 的图标）。
                if (Icon.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    var dataBmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                    _icon = dataBmp;
                    MarkLoadedWhenOpen(dataBmp);
                    _ = LoadDataUriAsync(Icon, dataBmp);
                    return _icon;
                }

                if (Icon.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    AppIconCache.TryGet(Icon, out var localHit, out var stale);   // 本机有没有这张图（含陈旧的）

                    // ① 本机有图（不管新不新鲜）→ 直接加载，零网络、秒开；陈旧的由后台换新。
                    //    ⛔ 不要让陈旧图标走「远端源 + ImageFailed 再同步换回本地」这条路（2026-12-24）：
                    //    网络取不到图时，在 ImageFailed 回调里同步改 ImageBrush.ImageSource 会把
                    //    Microsoft.UI.Xaml 打崩（0xc000027b／8000ffff，同一偏移稳定复现），而且列表
                    //    首屏本来就不该等网络。旧图先顶着，新图落盘后由 RefreshStaleIconAsync 换源。
                    if (localHit is { } c)
                    {
                        _icon = c;
                        _iconLocalFromCache = true;
                        MarkLoadedWhenOpen(c);

                        // ⛔ 必须在这里就把占位收掉，不能只等 ImageOpened。
                        //    AppIconCache 的 _memo 复用**同一个 ImageSource 对象**：它可能早在别处
                        //    （列表页、或另一个软件用了同一张图）就已经 Opened 过，事件不会再触发，
                        //    结果就是图标明明画出来了、购物袋却一直盖在上面
                        //    （2026-10-24 Nick 报的「图标有加载但仍显示购物袋」，位置飘忽正是这个原因）。
                        //    本机文件不存在"网络失败"这一说，直接视为已加载是安全的。
                        _iconLoaded = true;

                        // ⚠️ 必须在这里就发通知：有的调用方是**先给占位符号求值、之后才取 IconImage**的
                        //    （首页推荐卡就是先建 monogram 再取 crisp），不发这一下它永远读不到已加载。
                        Raise(nameof(IconPlaceholder));

                        if (stale) _ = RefreshStaleIconAsync(Icon);
                        return _icon;
                    }

                    // ② 本机没有 → 网络优先：优先规范镜像地址（iconMirror，自有域名可达性好），没有镜像
                    //    再用原地址；同时后台下载落盘（主地址连不上时落到镜像地址），下次打开直接走 ①。
                    var remote = MakeRemoteSource(RemoteIconSourceUrl);
                    _icon = remote;
                    MarkLoadedWhenOpen(remote);
                    _ = AppIconCache.EnsureCachedAsync(Icon, IconMirror);
                    return _icon;
                }

                // 非 http（打包内资源等）→ 本地路径直接加载
                var local = MakeLocalSource(Icon);
                _icon = local;
                MarkLoadedWhenOpen(local);
                _iconLoaded = local is not null;   // 同上：本地源不等 Opened，直接收起占位
                if (_iconLoaded) Raise(nameof(IconPlaceholder));
                return _icon;
            }
            catch { /* 图标地址坏了就当没有 */ }
            return _icon;
        }
    }

    /// <summary>远程 http 源（和原来一致：SVG 走 SvgImageSource，其余限宽 128 解码）。</summary>
    private static Microsoft.UI.Xaml.Media.ImageSource MakeRemoteSource(string icon)
    {
        var uri = new Uri(icon);
        // SVG 图标（chrome 等）BitmapImage 解不了 → 用 SvgImageSource 解（矢量，缩放不糊）
        if (uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(uri);
        // ⚠️ DecodePixelWidth 必须在 UriSource 之前设：设完 UriSource 就按原尺寸开始解码了。
        // 卡片上图标最大也就 92px（详情页），按原图解码（动不动 256/512）纯属浪费：
        // 教学机 8G 内存，一页 50 多个图标就是几十 MB。这里限宽解码（等比，高度自动）。
        var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 128 };
        bmp.UriSource = uri;
        return bmp;
    }

    /// <summary>本地路径源（file://，限宽 128 解码；SVG 走 SvgImageSource）。</summary>
    private static Microsoft.UI.Xaml.Media.ImageSource? MakeLocalSource(string icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        try
        {
            var uri = new Uri("file:///" + icon.Replace('\\', '/'));
            if (icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                return new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(uri);
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 128 };
            bmp.UriSource = uri;
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>
    /// 给源挂上「加载成功/失败」事件，驱动占位字形（购物袋）的显隐。
    /// ⚠️ 依赖绑定写成 <c>Mode=OneWay</c>：x:Bind 默认是一次性的 OneTime，那样 Raise 传不到界面。
    /// ⛔ 回调里只延后更新占位字形（见 <see cref="SetLoadedAsync"/>），⛔ 不要同步 Raised 或更换 <see cref="IconImage"/>。
    /// </summary>
    private void MarkLoadedWhenOpen(Microsoft.UI.Xaml.Media.ImageSource? src)
    {
        if (src is null) return;
        if (src is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bmp)
        {
            bmp.ImageOpened += (_, _) => SetLoadedAsync(true);
            bmp.ImageFailed += (_, _) =>
            {
                Core.AppLog.Debug("icon", "解码失败：" + Icon);
                if (_iconLocalFromCache && !_localEvicted)
                {
                    // 本地缓存文件本身坏了（例如以前把网页/截断内容当图标缓存了下来）：删掉，下次重下。
                    _localEvicted = true;
                    AppIconCache.EvictLocal(Icon);
                }
                SetLoadedAsync(false);
            };
        }
        else if (src is Microsoft.UI.Xaml.Media.Imaging.SvgImageSource svg)
        {
            // ⚠️ SvgImageSource 只有 Opened，没有 Failed 事件；解不出来就一直等着，
            // 占位字形自然留在那儿（正好是想的效果）。
            svg.Opened += (_, _) => SetLoadedAsync(true);
        }
    }

    /// <summary>data URI 图标（<c>data:image/...;base64,...</c>）解码为位图；失败时保持占位首字。</summary>
    private static async Task LoadDataUriAsync(string dataUri, Microsoft.UI.Xaml.Media.Imaging.BitmapImage bmp)
    {
        try
        {
            var idx = dataUri.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return;
            var bytes = Convert.FromBase64String(dataUri[(idx + 8)..]);
            using var ms = new System.IO.MemoryStream(bytes);
            using var ras = ms.AsRandomAccessStream();
            await bmp.SetSourceAsync(ras);
        }
        catch (Exception ex)
        {
            Core.AppLog.Debug("icon", "data URI 图标加载失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 把「已加载」状态改到下一轮 UI 再通知界面（2026-12-24）。
    /// ⛔ 不要在 ImageOpened / ImageFailed 回调里同步 <c>Raise(IconPlaceholder)</c>：
    ///    XAML 正在处理图像源事件，同步改绑定会触发列表项可见性重排 / 容器复用，
    ///    在 Microsoft.UI.Xaml.dll 里打崩（0xc000027b／8000ffff，偏移 0x3a9dbd，进入软件下载页必现）。
    /// </summary>
    private void SetLoadedAsync(bool loaded)
    {
        var q = App.MainWindow?.DispatcherQueue;
        if (q is null)
        {
            if (_iconLoaded == loaded) return;
            _iconLoaded = loaded;
            Raise(nameof(IconPlaceholder));
            return;
        }

        q.TryEnqueue(() =>
        {
            try
            {
                if (_iconLoaded == loaded) return;
                _iconLoaded = loaded;
                Raise(nameof(IconPlaceholder));
            }
            catch { /* 绑定目标可能已经释放 */ }
        });
    }

    /// <summary>
    /// 陈旧图标的后台换新：落盘成功后重新取新鲜本地源，回到 UI 线程换掉当前图标并通知界面
    /// （2026-12-19，清单 05：调用方不能把陈旧值当最终结果一直显示）。
    /// 2026-12-24 起所有格式的陈旧图标都走这里，本地旧图先显示，不因网络失败崩掉或空着。
    /// </summary>
    private async Task RefreshStaleIconAsync(string icon)
    {
        try
        {
            var updated = await AppIconCache.EnsureCachedAsync(icon, IconMirror);
            if (!updated) return;

            void Apply()
            {
                try
                {
                    if (!AppIconCache.TryGet(icon, out var fresh, out var stillStale) || fresh is null || stillStale) return;
                    _icon = fresh;
                    _iconLoaded = true;
                    _iconBrush = null;
                    _iconBrushMade = false;
                    Raise(nameof(IconImage));
                    Raise(nameof(IconPlaceholder));
                }
                catch { /* 换源失败保留旧图，下次进入页面按新缓存重建 */ }
            }

            var q = App.MainWindow?.DispatcherQueue;
            if (q is null || q.HasThreadAccess) Apply();
            else q.TryEnqueue(Apply);
        }
        catch { /* 网络失败时继续显示旧图（本来就是兜底），下次访问会再试 */ }
    }

    private Microsoft.UI.Xaml.Media.Brush? _iconBrush;
    private bool _iconBrushMade;

    /// <summary>
    /// 图标当画刷用（详情页顶栏、推荐列表的圆角小图标）。
    /// ⛔ 本项目的圆角 Border **不会裁剪子元素**，所以只能用 Background 画，
    /// 不能把 Image 放进去指望圆角生效（详情页大图标一直是这么做的）。
    /// </summary>
    public Microsoft.UI.Xaml.Media.Brush? IconBrush
    {
        get
        {
            if (_iconBrushMade) return _iconBrush;
            _iconBrushMade = true;
            try
            {
                if (IconImage is { } image)
                {
                    _iconBrush = new Microsoft.UI.Xaml.Media.ImageBrush
                    {
                        ImageSource = image,
                        Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill,
                        AlignmentX = Microsoft.UI.Xaml.Media.AlignmentX.Center,
                        AlignmentY = Microsoft.UI.Xaml.Media.AlignmentY.Center,
                    };
                }
            }
            catch { /* 取不到就当没有，界面用占位字形兜底 */ }
            return _iconBrush;
        }
    }

    // 搜索用：名称 + 简介 + id 都参与匹配
    public bool Matches(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var k = keyword.Trim();
        return Has(Name, k) || Has(Tagline, k) || Has(Id, k) || Has(Description, k);
    }

    private static bool Has(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
}

/// <summary>分类（对应 软件数据/categories.json）。</summary>
public sealed class DownloadCategory
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    /// <summary>界面用：分类显示名 + 该类软件数量。</summary>
    public string Display { get; set; } = "";
}

/// <summary>
/// 一个操作系统平台（对应 软件数据/platforms.json 的顶层项）。
/// 只取 key / name 两级：versions 里那些细分版本（XP / 7 / 10 / 11…）
/// 现在只有提交页的「系统版本」多选会用到，列表筛选不展开（与网页版下拉一致）。
/// </summary>
public sealed class DownloadPlatform
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>数据加载问题（首屏红条用；逻辑与网页端 dataLoadIssues 一致）。</summary>
public sealed class DataIssue
{
    public string File { get; set; } = "";
    public string Message { get; set; } = "";
}
