using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 内容图标（软件清单里的图标）统一入口（2026-12-19，v1.3 清单 05）。
///
/// <para>
/// 职责分三块：
/// ① <b>可见区预取</b>：<see cref="PrefetchRange"/> 只处理页面给出的「可见及邻近项」区间，
///    并发上限 <see cref="MaxPrefetchConcurrency"/>，按目标像素宽度解码，结果进
///    <see cref="AppIconCache"/> 的有上限内存缓存；<b>只读本地新鲜缓存，绝不发起网络请求</b>
///    （首屏不因预取联网）。
/// ② <b>陈旧值判定</b>：同步消费者用 <see cref="GetFreshLocalIcon"/> 只拿新鲜本地图；
///    搜索用 <see cref="GetSearchIcon"/> 遇到陈旧值改走远端新地址（同时后台刷新本地缓存），
///    不再把上一纪元的旧图当最终结果显示。
/// ③ <b>远端源构造</b>：按目标尺寸档位解码，避免整张原图进内存。
/// </para>
///
/// ⚠️ 创建 XAML 图像对象必须在 UI 线程；本类方法都从 UI 线程调用。
/// </summary>
public static class ContentIcons
{
    /// <summary>默认解码像素宽度（软件卡片 48 / 详情页 92 在常见缩放下都由这一档覆盖）。</summary>
    public const int DefaultPixels = 128;

    /// <summary>预取并发上限：同时最多解码 2 张本地图标。</summary>
    public const int MaxPrefetchConcurrency = 2;

    /// <summary>一次预取请求最多处理的条目数（防止整表误传把队列撑爆）。</summary>
    public const int MaxPrefetchItems = 96;

    private sealed class PrefetchRequest
    {
        public int Id;
        public int Bucket;
        public long Generation;
        public string[] Urls = Array.Empty<string>();
        public int Next = -1;
    }

    private static PrefetchRequest? _request;
    private static int _requestCounter;

    /// <summary>取消排队中的预取（离开页面 / 切换筛选时调用）。已开始的解码会自然结束。</summary>
    public static void CancelPrefetch()
    {
        _request = null;
        Interlocked.Increment(ref _requestCounter);
    }

    /// <summary>
    /// 对 <paramref name="urls"/> 的 [<paramref name="startIndex"/>, start+count) 区间做本地预取。
    /// 调用方只传可见及邻近项；重复地址、已在新鲜内存缓存中的项会跳过；
    /// 本地没有或已陈旧的文件直接跳过（不联网，按需加载路径会在真正显示时处理）。
    /// </summary>
    public static void PrefetchRange(IReadOnlyList<string?>? urls, int startIndex, int count, int targetPixels = DefaultPixels)
    {
        if (urls is null || urls.Count == 0 || count <= 0) return;
        try
        {
            var first = Math.Max(0, startIndex);
            var last = Math.Min(urls.Count, first + count);
            if (last <= first) return;

            var bucket = AppIconCache.BucketOf(targetPixels);
            var gen = AppIconCache.Generation;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new List<string>();

            for (var i = first; i < last && queue.Count < MaxPrefetchItems; i++)
            {
                var url = urls[i];
                if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(url)) continue;
                if (AppIconCache.HasFreshMemo(url, bucket)) continue;
                if (!AppIconCache.TryGetFreshLocalPath(url, out _, out var fileGen) || fileGen != gen) continue;
                queue.Add(url);
            }

            var id = Interlocked.Increment(ref _requestCounter);
            if (queue.Count == 0)
            {
                _request = null;
                return;
            }

            var req = new PrefetchRequest
            {
                Id = id,
                Bucket = bucket,
                Generation = gen,
                Urls = queue.ToArray(),
            };
            _request = req;

            var workers = Math.Min(MaxPrefetchConcurrency, req.Urls.Length);
            for (var w = 0; w < workers; w++)
                _ = RunWorkerAsync(req);
        }
        catch (Exception ex)
        {
            Core.AppLog.Swallow("icons", "ContentIcons.PrefetchRange", ex);
        }
    }

    private static async Task RunWorkerAsync(PrefetchRequest req)
    {
        while (true)
        {
            if (!ReferenceEquals(Volatile.Read(ref _request), req)) return;
            var index = Interlocked.Increment(ref req.Next);
            if (index >= req.Urls.Length) return;

            var url = req.Urls[index];
            try
            {
                if (!AppIconCache.TryGetFreshLocalPath(url, out var path, out var gen) || gen != req.Generation) continue;
                await DecodeAndStoreAsync(url, path, req.Bucket, req.Generation);
            }
            catch (Exception ex)
            {
                // 单张图解码失败不影响其它项；按需路径还有 UriSource 加载兜底。
                Core.AppLog.Swallow("icons", "ContentIcons.Prefetch.Decode", ex);
            }
        }
    }

    private static async Task DecodeAndStoreAsync(string url, string path, int bucket, long generation)
    {
        if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            var svg = new SvgImageSource(new Uri("file:///" + path.Replace('\\', '/')));
            AppIconCache.StoreDecoded(url, bucket, svg, generation);
            return;
        }

        var bmp = new BitmapImage { DecodePixelWidth = bucket };
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var ras = fs.AsRandomAccessStream())
        {
            await bmp.SetSourceAsync(ras);
        }
        AppIconCache.StoreDecoded(url, bucket, bmp, generation);
    }

    /// <summary>只返回**新鲜**的本地缓存源；陈旧或缺失返回 null（调用方不得把旧图当最终结果）。</summary>
    public static ImageSource? GetFreshLocalIcon(string? url, int targetPixels = DefaultPixels)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!AppIconCache.TryGet(url, targetPixels, out var source, out var stale)) return null;
        return stale ? null : source;
    }

    /// <summary>
    /// 搜索等同步列表用：新鲜本地图直接用；陈旧值则不显示旧图，改用远端地址并在后台刷新本地缓存；
    /// 本地根本没有时返回 null（不因构建搜索列表触发联网）。
    /// </summary>
    public static ImageSource? GetSearchIcon(string? url, int targetPixels = 48)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;

        if (AppIconCache.TryGet(url, targetPixels, out var source, out var stale))
        {
            if (!stale) return source;
            _ = AppIconCache.EnsureCachedAsync(url);
            try { return MakeRemoteSource(url, targetPixels); }
            catch { return null; }
        }
        return null;
    }

    /// <summary>创建按目标像素档位解码的远端源（SVG 走 SvgImageSource）。</summary>
    public static ImageSource MakeRemoteSource(string url, int targetPixels)
    {
        var uri = new Uri(url);
        var bucket = AppIconCache.BucketOf(targetPixels);
        if (uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return new SvgImageSource(uri);

        var bmp = new BitmapImage { DecodePixelWidth = bucket };
        bmp.UriSource = uri;
        return bmp;
    }

    /// <summary>清空图标缓存（内存 LRU + 磁盘文件，设置页清理与诊断用）；返回删除的磁盘文件数。</summary>
    public static int ClearCaches()
    {
        CancelPrefetch();
        return AppIconCache.ClearAll();
    }
}
