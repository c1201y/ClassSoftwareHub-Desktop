using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 应用图标本地磁盘缓存（2026-12-19，v1.3 清单 05 重做「新鲜/陈旧 + 纪元」）。
///
/// <para>
/// 把 http(s) 图标下载并落盘到本地（按 URL 哈希命名，扩展名按原地址后缀判定），
/// 之后一律从本地 <c>file://</c> 加载，不再每次打开页面都重新联网下载。
/// </para>
///
/// 用法（见 <see cref="Data.SoftwareApp.IconImage"/>）：
///   · <see cref="TryGet(string, out ImageSource?, out bool)"/> —— 同步：本地有文件就返回源，
///     并用 <c>stale</c> 说明它是不是上一纪元留下的（陈旧值调用方要处理：可以临时兜底、但不能当最终结果）。
///   · <see cref="EnsureCachedAsync"/> —— 后台下载并落盘（同一 URL + 同一纪元只发一次；失败有冷却）。
///   · <see cref="MarkStale"/>      —— 内容更新后**按 URL 精确标记**换过图的图标（2026-12-24 起，不再整体抬高纪元）。
///   · <see cref="Invalidate"/>       —— 整体抬高纪元（手动/兜底用）：旧文件全算陈旧、内存缓存清空；
///     **已经在途的旧纪元下载完成时会丢弃结果，绝不覆盖新纪元图标**。
///
/// 纪元（epoch）：<c>icons\.epoch</c> 的最后修改时间就是当前纪元起点；
/// 文件 mtime 早于它 = 上一纪元留下的陈旧缓存。精确失效率用 <c>icons\.stale</c>（按 URL 哈希记一行），
/// 成功换新后自动从该集合摘掉，因此只会刷新真正换过图的那几个。
///
/// 内存缓存：有上限 LRU（<see cref="MemoCapacity"/> 条），按解码宽度分档；可整体清空，
/// 磁盘缓存也有上限（<see cref="PruneDisk"/>），下载满 16 次自动回收一次。
/// </summary>
public static class AppIconCache
{
    private static readonly string Dir =
        Path.Combine(ShellConfig.CachedContentDir, "icons");

    /// <summary>内存中最多保留的已解码图标源数量（不同 URL / 宽度档 / 纪元各占一格，超限淘汰最久未用）。</summary>
    public const int MemoCapacity = 256;

    /// <summary>磁盘缓存默认最多保留的文件数。</summary>
    public const int DefaultMaxDiskFiles = 512;

    /// <summary>磁盘缓存默认最长保留时间。</summary>
    private static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(90);

    private readonly record struct MemoKey(string Url, int Pixels, long Gen);
    private readonly record struct MemoValue(ImageSource Source, bool Stale);
    private readonly record struct EpochState(DateTime? Utc, long Gen);
    private readonly record struct InflightKey(string Url, long Gen);

    // 进程内二次加速：已建好的源直接复用（有上限，避免长会话无限累积）。
    private static readonly LruCache<MemoKey, MemoValue> _memo = new(MemoCapacity);

    // 同一 URL + 同一纪元同时只下载一次（多个页面/卡片共享同一个在途任务）。
    private static readonly ConcurrentDictionary<InflightKey, Lazy<Task<bool>>> _inflight = new();

    // 失败冷却：同一 URL + 同一纪元下载失败后 2 分钟内不再重复尝试，避免每次重建卡片都重拉一遍。
    private static readonly ConcurrentDictionary<InflightKey, DateTime> _failedAt = new();
    private static readonly TimeSpan RetryCooldown = TimeSpan.FromMinutes(2);

    private static readonly object EpochGate = new();
    private static readonly object PruneGate = new();
    private static DateTime? _epochUtc;
    private static long _generation;
    private static bool _epochLoaded;
    private static int _commitCount;

    /// <summary>缓存「纪元」标记文件。它的最后修改时间就是本轮缓存的起点。</summary>
    private static string EpochFile => Path.Combine(Dir, ".epoch");

    /// <summary>按 URL 精确标记「内容已换、需要重新拉」的图标哈希集合（一行一个 16 位哈希）。</summary>
    private static string StaleFile => Path.Combine(Dir, ".stale");

    // 精确陈旧集合：持久化在 .stale 里，成功换新后移除；受 EpochGate 保护。
    private static readonly HashSet<string> _staleNames = new(StringComparer.OrdinalIgnoreCase);
    private static bool _staleLoaded;

    /// <summary>当前内存缓存条目数（诊断与测试用）。</summary>
    public static int MemoryCount => _memo.Count;

    /// <summary>当前纪元代次（每次内容失效/外部纪元文件变化都会递增）。</summary>
    public static long Generation => CurrentEpoch().Gen;

    private static bool IsHttp(string url) =>
        !string.IsNullOrWhiteSpace(url) &&
        url.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    private static string ExtOf(string url)
    {
        var q = url.IndexOf('?');
        var path = q >= 0 ? url[..q] : url;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".svg" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp"
            ? ext : ".img";
    }

    private static string NameOf(string url)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url));
        var hex = Convert.ToHexString(bytes)[..16];   // 16 位足够区分，文件名也短
        return hex + ExtOf(url);
    }

    private static string PathOf(string url) => Path.Combine(Dir, NameOf(url));

    /// <summary>把请求像素宽度归到固定档位：避免同一张图按 37/38/39 解出无数份。</summary>
    public static int BucketOf(int pixels)
    {
        if (pixels <= 32) return 32;
        if (pixels <= 48) return 48;
        if (pixels <= 64) return 64;
        if (pixels <= 96) return 96;
        if (pixels <= 128) return 128;
        if (pixels <= 192) return 192;
        return 256;
    }

    /// <summary>
    /// 同步尝试从本地缓存取图标源（默认按 128 像素档解码）。
    /// 命中（文件在，无论新鲜与否）返回 true —— 陈旧也照样返回，调用方据此决定要不要联网换新的。
    /// </summary>
    public static bool TryGet(string url, out ImageSource? source, out bool stale)
        => TryGet(url, 128, out source, out stale);

    /// <summary>同上，可指定目标解码像素宽度（会自动归入档位，按目标尺寸解码）。</summary>
    /// <param name="stale">true = 上一纪元留下的旧图，内容可能已变，调用方不应把它当最终结果。</param>
    public static bool TryGet(string url, int pixels, out ImageSource? source, out bool stale)
    {
        source = null;
        stale = false;
        if (!IsHttp(url)) return false;

        var epoch = CurrentEpoch();
        var bucket = BucketOf(pixels);
        if (_memo.TryGet(new MemoKey(url, bucket, epoch.Gen), out var cached))
        {
            source = cached.Source;
            stale = cached.Stale;
            return true;
        }

        var p = PathOf(url);
        bool exists;
        try { exists = File.Exists(p); } catch { exists = false; }
        if (!exists) return false;

        stale = IsStale(p, epoch.Utc);
        var made = MakeSource(p, bucket);
        _memo.Set(new MemoKey(url, bucket, epoch.Gen), new MemoValue(made, stale));
        source = made;
        return true;
    }

    /// <summary>
    /// 本地缓存文件的物理路径（不论新鲜与否）。
    /// 给「拿不到网络图也必须有点东西可用」的场合（图标主色提取、兜底读字节）。
    /// </summary>
    public static bool TryGetLocalPath(string url, out string path)
    {
        path = "";
        if (!IsHttp(url)) return false;

        var p = PathOf(url);
        if (!File.Exists(p)) return false;

        path = p;
        return true;
    }

    /// <summary>本地缓存文件存在且**新鲜**时才返回路径（陈旧文件不算，避免调用方拿旧图当新图）。</summary>
    public static bool TryGetFreshLocalPath(string url, out string path)
    {
        path = "";
        if (!IsHttp(url)) return false;
        var epoch = CurrentEpoch();
        var p = PathOf(url);
        if (!File.Exists(p)) return false;
        if (IsStale(p, epoch.Utc)) return false;
        path = p;
        return true;
    }

    internal static bool TryGetFreshLocalPath(string url, out string path, out long generation)
    {
        path = "";
        generation = 0;
        if (!IsHttp(url)) return false;
        var epoch = CurrentEpoch();
        var p = PathOf(url);
        if (!File.Exists(p)) return false;
        if (IsStale(p, epoch.Utc)) return false;
        path = p;
        generation = epoch.Gen;
        return true;
    }

    internal static bool HasFreshMemo(string url, int pixels)
    {
        var epoch = CurrentEpoch();
        return _memo.TryGet(new MemoKey(url, BucketOf(pixels), epoch.Gen), out var m) && !m.Stale;
    }

    /// <summary>存放预取解码好的源；如果解码期间纪元已变则丢弃（旧代结果不得进入新代缓存）。</summary>
    internal static bool StoreDecoded(string url, int pixels, ImageSource source, long expectedGeneration)
    {
        var epoch = CurrentEpoch();
        if (epoch.Gen != expectedGeneration) return false;
        _memo.Set(new MemoKey(url, BucketOf(pixels), epoch.Gen), new MemoValue(source, false));
        return true;
    }

    /// <summary>
    /// 使本机图标缓存整体失效（标记为陈旧）：抬高纪元并把内存缓存清空。
    /// 手动清理 / 兜底用；**日常内容同步不再调用它** —— 那会把所有图标都判成陈旧，
    /// 哪怕只有一两个软件换了图（见 <see cref="MarkStale"/>）。
    ///
    /// ⛔ **故意不删文件**：删了之后到重新下载成功之前有一段空窗，界面只能显示占位字形。
    ///    标记陈旧时旧文件还在，界面可先用旧图兜底、同时按需换新；在途的旧代下载也会被丢弃。
    /// </summary>
    public static void Invalidate()
    {
        BumpEpoch("图标缓存整体标记为陈旧（新纪元），旧请求结果将被丢弃");
    }

    /// <summary>
    /// 按 URL 精确把指定图标标记为陈旧（软件数据同步时只传「真的换过图」的那几个）。
    /// 其余图标保持新鲜、不再被误判成陈旧而重复下载。
    ///
    /// <para>
    /// 陈旧哈希会持久化到 <c>icons\.stale</c>，重启后仍然有效，直到该图标重新下载成功落盘
    /// （<see cref="FetchAndCommitAsync"/> 里自动摘除）。代次同时递增，旧代在途下载结果会被丢弃。
    /// </para>
    /// </summary>
    public static void MarkStale(IEnumerable<string> urls)
    {
        var names = new List<string>();
        foreach (var url in urls)
        {
            if (!IsHttp(url)) continue;
            var name = Path.GetFileNameWithoutExtension(NameOf(url));
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        if (names.Count == 0) return;

        var added = 0;
        try
        {
            Directory.CreateDirectory(Dir);
            lock (EpochGate)
            {
                RefreshEpochLocked();
                EnsureStaleLoadedLocked();
                foreach (var name in names)
                    if (_staleNames.Add(name)) added++;

                if (added == 0) return;

                PersistStaleLocked();

                // 代次递增：在途的旧内容下载结果一律作废，内存里按旧图建的源也全部丢掉重建。
                _generation++;
                if (_generation <= 0) _generation = 1;
                _memo.RemoveWhere(static _ => true);
                _failedAt.Clear();
            }

            IconPalette.Invalidate();
            Core.AppLog.Info("cache", $"{added} 个图标已精确标记为陈旧（仅换过图的），其余保持新鲜");
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("cache", ex, "精确标记陈旧图标");
        }
    }

    private static void EnsureStaleLoadedLocked()
    {
        if (_staleLoaded) return;
        _staleLoaded = true;
        try
        {
            if (!File.Exists(StaleFile)) return;
            foreach (var line in File.ReadAllLines(StaleFile))
            {
                var name = line.Trim();
                if (name.Length > 0) _staleNames.Add(name);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Swallow("cache", "AppIconCache.加载陈旧集合", ex);
        }
    }

    private static void PersistStaleLocked()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (_staleNames.Count == 0)
            {
                if (File.Exists(StaleFile)) File.Delete(StaleFile);
                return;
            }
            var tmp = StaleFile + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllLines(tmp, _staleNames, new System.Text.UTF8Encoding(false));
            File.Move(tmp, StaleFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Core.AppLog.Swallow("cache", "AppIconCache.保存陈旧集合", ex);
        }
    }

    /// <summary>清空内存与磁盘缓存（设置页清理缓存、诊断用）。旧纪元在途下载会因纪元变化被丢弃。</summary>
    public static int ClearAll()
    {
        BumpEpoch("图标缓存已清空（内存与磁盘）");
        lock (EpochGate)
        {
            EnsureStaleLoadedLocked();
            _staleNames.Clear();
            try { if (File.Exists(StaleFile)) File.Delete(StaleFile); }
            catch (Exception ex) { Core.AppLog.Swallow("cache", "AppIconCache.ClearAll.RemoveStale", ex); }
        }
        var removed = 0;
        try
        {
            if (Directory.Exists(Dir))
            {
                foreach (var file in Directory.EnumerateFiles(Dir))
                {
                    // 元文件（.epoch / .stale）保留
                    if (Path.GetFileName(file).StartsWith('.')) continue;
                    try
                    {
                        File.Delete(file);
                        removed++;
                    }
                    catch (Exception ex)
                    {
                        Core.AppLog.Swallow("cache", "AppIconCache.ClearAll.Delete", ex);
                    }
                }
            }
            Core.AppLog.Info("cache", $"图标缓存已清理：删除 {removed} 个文件");
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("cache", ex, "清理图标缓存");
        }
        return removed;
    }

    /// <summary>清空内存缓存（不删磁盘文件）。</summary>
    public static void ClearMemory() => _memo.RemoveWhere(static _ => true);

    /// <summary>
    /// 磁盘缓存回收：只保留最近使用的 <paramref name="maxFiles"/> 个、且不超过 <paramref name="maxAge"/>；
    /// 顺带清掉超过 1 小时的临时下载文件。返回删除数量。只在自家 <c>icons</c> 目录里操作。
    /// </summary>
    public static int PruneDisk(int maxFiles = DefaultMaxDiskFiles, TimeSpan? maxAge = null)
    {
        lock (PruneGate)
        {
            return PruneCore(maxFiles, maxAge ?? DefaultMaxAge);
        }
    }

    private static int PruneCore(int maxFiles, TimeSpan maxAge)
    {
        var removed = 0;
        try
        {
            if (!Directory.Exists(Dir)) return 0;
            var now = DateTime.UtcNow;
            var files = new List<(string Path, DateTime Mtime)>();
            foreach (var file in Directory.EnumerateFiles(Dir))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith('.')) continue;   // 元文件（.epoch / .stale）

                DateTime mtime;
                try { mtime = File.GetLastWriteTimeUtc(file); } catch { continue; }

                // 半截临时文件（.part / .tmp）：超过 1 小时的一律清掉
                if (name.Contains(".part", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    if (now - mtime > TimeSpan.FromHours(1))
                    {
                        try { File.Delete(file); removed++; } catch (Exception ex) { Core.AppLog.Swallow("cache", "AppIconCache.Prune.Temp", ex); }
                    }
                    continue;
                }

                files.Add((file, mtime));
            }

            files.Sort(static (a, b) => b.Mtime.CompareTo(a.Mtime));
            for (var i = 0; i < files.Count; i++)
            {
                var overCap = i >= Math.Max(0, maxFiles);
                var tooOld = now - files[i].Mtime > maxAge;
                if (!overCap && !tooOld) continue;
                try
                {
                    File.Delete(files[i].Path);
                    removed++;
                }
                catch (Exception ex)
                {
                    Core.AppLog.Swallow("cache", "AppIconCache.Prune.Delete", ex);
                }
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Swallow("cache", "AppIconCache.Prune", ex);
        }
        return removed;
    }

    /// <summary>单条线路的超时上限。取 8 秒：图标是小文件，8 秒干不完基本就是这条线走不通了。</summary>
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(8);

    /// <summary>上次走通的公益镜像（进程内记住即可，下次优先试它，不必每次都从头陪一遍超时）。</summary>
    private static MirrorChannel? _lastGoodMirror;

    /// <summary>
    /// 后台把图标下载到本地缓存（幂等：新鲜、正在下、或刚失败处于冷却期都直接返回）。
    /// 返回是否在新纪元内成功落盘；旧纪元结果会被丢弃并返回 false。
    /// <paramref name="fallbackUrl"/> 为主地址不可用时兜底的规范镜像地址（<c>iconMirror</c>），
    /// 成功时仍按主地址的缓存键落盘（2026-12-24）。
    /// </summary>
    public static async Task<bool> EnsureCachedAsync(string url, string? fallbackUrl = null, CancellationToken ct = default)
    {
        if (!IsHttp(url)) return false;

        var epoch = CurrentEpoch();
        var target = PathOf(url);
        if (File.Exists(target) && !IsStale(target, epoch.Utc)) return true;

        var key = new InflightKey(url, epoch.Gen);
        if (_failedAt.TryGetValue(key, out var failedAt) && DateTime.UtcNow - failedAt < RetryCooldown)
            return false;
        if (_inflight.TryGetValue(key, out var running))
            return await running.Value.ConfigureAwait(false);

        var lazy = new Lazy<Task<bool>>(
            () => FetchAndCommitAsync(url, epoch, fallbackUrl, ct),
            LazyThreadSafetyMode.ExecutionAndPublication);
        var actual = _inflight.GetOrAdd(key, lazy);
        try
        {
            return await actual.Value.ConfigureAwait(false);
        }
        finally
        {
            // 只由创建者摘除：并发进来共享同一个 Lazy 的调用方不能把别人的在途任务提前删掉
            if (ReferenceEquals(actual, lazy) && _inflight.TryGetValue(key, out var current) && ReferenceEquals(current, actual))
                _inflight.TryRemove(key, out _);
        }
    }

    private static async Task<bool> FetchAndCommitAsync(string url, EpochState epoch, string? fallbackUrl, CancellationToken ct)
    {
        var target = PathOf(url);
        var key = new InflightKey(url, epoch.Gen);
        string? tmp = null;
        try
        {
            var bytes = await DownloadAsync(url, ct).ConfigureAwait(false);

            // 主地址取不到（或拿回来的是网页/错误页而不是图片）→ 试规范镜像地址（iconMirror）。
            if (!LooksLikeImage(bytes)
                && !string.IsNullOrWhiteSpace(fallbackUrl)
                && !string.Equals(fallbackUrl, url, StringComparison.OrdinalIgnoreCase))
            {
                var alt = await DownloadAsync(fallbackUrl!, ct).ConfigureAwait(false);
                if (LooksLikeImage(alt)) bytes = alt;
            }

            if (!LooksLikeImage(bytes))
            {
                _failedAt[key] = DateTime.UtcNow;
                Core.AppLog.Warn("cache", $"图标取不到（各条线路均失败）→ 暂用本机旧图：{Host(url)}");
                return false;
            }

            Directory.CreateDirectory(Dir);
            tmp = target + "." + Guid.NewGuid().ToString("N") + ".part";
            await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);

            var committed = false;
            var epochChanged = false;
            lock (EpochGate)
            {
                RefreshEpochLocked();
                if (_generation != epoch.Gen || _epochUtc != epoch.Utc)
                {
                    epochChanged = true;
                }
                else
                {
                    File.Move(tmp, target, overwrite: true);
                    tmp = null;
                    committed = true;

                    // 换新成功 → 从精确陈旧集合里摘掉这个 URL，持久化后重启也不会再判它陈旧。
                    EnsureStaleLoadedLocked();
                    var staleName = Path.GetFileNameWithoutExtension(target);
                    if (_staleNames.Remove(staleName)) PersistStaleLocked();
                }
            }

            if (epochChanged)
            {
                // 下载期间站点数据又更新了：这是旧纪元的图，绝不能覆盖新纪元的结果。
                Core.AppLog.Info("cache", $"图标下载完成但内容纪元已更新，丢弃旧代结果：{Host(url)}");
                return false;
            }

            if (committed)
            {
                _failedAt.TryRemove(key, out _);
                // 踢掉内存里按旧文件建的源（所有宽度档），让下次访问按新文件重建。
                _memo.RemoveWhere(k => string.Equals(k.Url, url, StringComparison.OrdinalIgnoreCase));
                var commits = Interlocked.Increment(ref _commitCount);
                if (commits == 1 || commits % 16 == 0)
                {
                    lock (PruneGate) { PruneCore(DefaultMaxDiskFiles, DefaultMaxAge); }
                }
            }
            return committed;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _failedAt[key] = DateTime.UtcNow;
            Core.AppLog.Exception("cache", ex, $"缓存图标 {Host(url)}");
            return false;
        }
        finally
        {
            if (tmp is not null)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) { Core.AppLog.Swallow("cache", "AppIconCache.清理临时文件", ex); }
            }
        }
    }

    /// <summary>日志里只留域名就够定位了（整条 URL 可能很长还带签名）。</summary>
    private static string Host(string url)
    {
        try { return new Uri(url).Host; } catch { return url; }
    }

    /// <summary>
    /// 走网络通道取字节：**GitHub 系地址交给 <see cref="GithubRoute"/> 换线路**（官方直连 → 公益镜像 → 自建节点，
    /// 一条不通换下一条），非 GitHub 地址不做改写、直接下。
    /// </summary>
    private static async Task<byte[]?> DownloadAsync(string url, CancellationToken ct)
    {
        if (Core.GithubMirror.IsMirrorableUrl(url))
        {
            var tried = new HashSet<string>(StringComparer.Ordinal);

            // ⓪ 本地反代开着就先走它（反代自己排线路链）；不行再按下面的老路来
            var proxied = LocalProxyRoute.Apply(url);
            if (!string.Equals(proxied, url, StringComparison.Ordinal) && tried.Add(proxied))
            {
                var proxiedBytes = await FetchAsync(proxied, ct).ConfigureAwait(false);
                if (proxiedBytes is { Length: > 0 })
                {
                    _lastGoodMirror = null;
                    return proxiedBytes;
                }
            }

            // ① 先按用户在设置里选的线路来
            foreach (var candidate in await GithubRoute.ResolveAsync(url, ct).ConfigureAwait(false))
            {
                tried.Add(candidate.Url);
                var bytes = await FetchAsync(candidate.Url, ct).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    _lastGoodMirror = null;         // 官方/自建这条通了就别惦记镜像了
                    return bytes;
                }
            }

            // ② 还是不行 ⇒ 公益镜像兜底一台一台试（仅图标允许：纯展示小图，不牵完整性）
            var ordered = new List<MirrorChannel>();
            var good = _lastGoodMirror;
            if (good is not null) ordered.Add(good);
            foreach (var channel in Core.GithubMirror.Channels)
                if (!ReferenceEquals(channel, good)) ordered.Add(channel);
            foreach (var channel in ordered)
            {
                var mirror = Core.GithubMirror.MirrorUrl(url, channel);
                if (!tried.Add(mirror)) continue;
                var bytes = await FetchAsync(mirror, ct).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    _lastGoodMirror = channel;
                    return bytes;
                }
            }
            return null;
        }
        return await FetchAsync(url, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 粗查下载内容是否像可显示的图片（PNG/JPEG/GIF/WebP/BMP/ICO/TIFF/AVIF/SVG）。
    /// 用来挡掉把网页（HTML 错误页、网站首页）当成图标缓存（2026-12-24）。
    /// </summary>
    private static bool LooksLikeImage([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] byte[]? b)
    {
        if (b is null || b.Length < 8) return false;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;    // PNG
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;                     // JPEG
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return true;         // GIF
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F'
            && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return true;    // WebP
        if (b[0] == 'B' && b[1] == 'M') return true;                                       // BMP
        if (b[0] == 0 && b[1] == 0 && (b[2] == 1 || b[2] == 2) && b[3] == 0) return true;  // ICO / CUR
        if (b[0] == 'I' && b[1] == 'I' && b[2] == 42 && b[3] == 0) return true;            // TIFF LE
        if (b[0] == 'M' && b[1] == 'M' && b[2] == 0 && b[3] == 42) return true;            // TIFF BE
        if (b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p') return true;         // AVIF / HEIF

        // SVG 是文本：跳过 BOM / 空白，允许 <svg 或 <?xml …<svg 开头
        var i = 0;
        if (b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) i = 3;
        while (i < b.Length && (b[i] == ' ' || b[i] == '\t' || b[i] == '\r' || b[i] == '\n')) i++;
        if (i < b.Length && b[i] == '<')
        {
            var head = System.Text.Encoding.UTF8.GetString(b, i, Math.Min(512, b.Length - i)).ToLowerInvariant();
            if (head.StartsWith("<svg") || (head.StartsWith("<?xml") && head.Contains("<svg"))) return true;
        }
        return false;
    }

    /// <summary>丢弃某个 URL 的本地缓存（本地文件损坏 / 解码失败时用），下次访问会重新下载。</summary>
    public static void EvictLocal(string url)
    {
        if (!IsHttp(url)) return;
        try
        {
            _memo.RemoveWhere(k => string.Equals(k.Url, url, StringComparison.OrdinalIgnoreCase));
            var p = PathOf(url);
            if (File.Exists(p)) File.Delete(p);
            foreach (var k in _failedAt.Keys)
            {
                if (string.Equals(k.Url, url, StringComparison.OrdinalIgnoreCase))
                    _failedAt.TryRemove(k, out _);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Swallow("cache", "AppIconCache.EvictLocal", ex);
        }
    }

    /// <summary>单条线路的下载尝试。失败返回 null（由调用方继续换线 / 兜底），不单独记日志。</summary>
    private static async Task<byte[]?> FetchAsync(string url, CancellationToken ct)
    {
        try
        {
            using var audit = Core.NetAudit.BeginScope("AppIconCache.图标下载");
            using var http = new HttpClient { Timeout = FetchTimeout };
            return await http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;   // 逐线路降级属于正常流程，最终由 EnsureCachedAsync 统一处置
        }
    }

    // ══════════════════ 纪元 ══════════════════

    private static EpochState CurrentEpoch()
    {
        lock (EpochGate)
        {
            RefreshEpochLocked();
            return new EpochState(_epochUtc, _generation);
        }
    }

    /// <summary>读磁盘上的纪元标记；与内存不一致就递增代次并丢弃旧代内存缓存（跨进程/外部写入也能感知）。</summary>
    private static void RefreshEpochLocked()
    {
        DateTime? disk = null;
        try
        {
            if (File.Exists(EpochFile)) disk = File.GetLastWriteTimeUtc(EpochFile);
        }
        catch
        {
            disk = _epochUtc;   // 读不到时沿用内存值，别把好好的缓存误判成换纪元
        }

        if (!_epochLoaded || disk != _epochUtc)
        {
            _epochLoaded = true;
            _epochUtc = disk;
            _generation++;
            if (_generation <= 0) _generation = 1;
            _memo.RemoveWhere(static _ => true);
            _failedAt.Clear();
        }
    }

    private static void BumpEpoch(string logMessage)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            lock (EpochGate)
            {
                RefreshEpochLocked();
                var next = DateTime.UtcNow;
                if (_epochUtc is { } prev && next <= prev) next = prev.AddMilliseconds(1);

                var tmp = EpochFile + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllText(tmp, next.ToString("o", CultureInfo.InvariantCulture));
                File.Move(tmp, EpochFile, overwrite: true);
                try { File.SetLastWriteTimeUtc(EpochFile, next); }
                catch (Exception ex) { Core.AppLog.Swallow("cache", "AppIconCache.BumpEpoch.SetTime", ex); }

                _epochUtc = SafeMtimeUtc(EpochFile) ?? next;
                _generation++;
                if (_generation <= 0) _generation = 1;
                _memo.RemoveWhere(static _ => true);
                _failedAt.Clear();
            }

            IconPalette.Invalidate();
            Core.AppLog.Info("cache", logMessage);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("cache", ex, "提升图标缓存纪元");
        }
    }

    /// <summary>这个缓存文件是不是陈旧（下载时间早于纪元起点，或已被 <see cref="MarkStale"/> 按 URL 精确点名）⇒ 内容可能已经变了。</summary>
    private static bool IsStale(string path, DateTime? epochUtc)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        lock (EpochGate)
        {
            EnsureStaleLoadedLocked();
            if (_staleNames.Contains(name)) return true;
        }

        if (epochUtc is null) return false;               // 还没发生过失效 ⇒ 谁都不算陈旧
        var wrote = SafeMtimeUtc(path);
        return wrote is { } w && w < epochUtc.Value;
    }

    private static DateTime? SafeMtimeUtc(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null; }
        catch { return null; }
    }

    /// <summary>把本地文件变成能绑到界面的源。⚠️ 必须在 UI 线程调。</summary>
    private static ImageSource MakeSource(string file, int bucket)
    {
        var uri = new Uri("file:///" + file.Replace('\\', '/'));
        if (file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return new SvgImageSource(uri);
        // ⚠️ DecodePixelWidth 必须在 UriSource 之前设：设完 UriSource 就开始解码了
        var bmp = new BitmapImage { DecodePixelWidth = bucket };
        bmp.UriSource = uri;
        return bmp;
    }
}
