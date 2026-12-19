using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>长截屏结束后的产物。</summary>
public sealed class ScrollShot
{
    /// <summary>拼好的长图；失败时为 null。</summary>
    public ScreenFrame? Frame { get; init; }

    /// <summary>一共接了几次（不含首屏）。</summary>
    public int Appends { get; init; }

    /// <summary>给用户看的一句话。</summary>
    public string Note { get; init; } = "";
}

/// <summary>
/// 交互式长截屏（2026-12-06 重做）。
///
/// <para>
/// 跟上一版的区别是**谁在滚**：上一版由程序自己发滚轮，只能对整窗口做，
/// 滚到哪、滚多久全由程序定 —— 那不是长截屏，是自动滚一遍。浏览器里只截到一张 16:9 就是这个原因。
/// 这一版：用户框一块**任意区域**，之后自己用滚轮上下滚，滚到想要的尽头点「完成」。
/// 程序只做一件事：盯着这块区域，把露出来的新内容接到长图上。
/// </para>
///
/// <para>
/// 几个必须做对的地方（都是实测踩出来的）：
/// </para>
/// <list type="bullet">
/// <item>
/// **固定条带只留一份**：网页的吸顶导航、窗口的状态栏，滚动时不动。直接按重叠拼会让它们
/// 在长图里重复出现。这里先求出「上下两端在两帧里都不动的行」，把它们排除在拼接之外。
/// </item>
/// <item>
/// **位移按像素差异择优**：正文有大量相似行（编号列表、表格）时，"第一个对得上"的位移常常是错的。
/// </item>
/// <item>
/// **比对要跳过滚动条、带容差**：窗口内置滚动条的滑块每帧都在动，逐字节比对永远对不上。
/// </item>
/// <item>
/// **往回滚不能重复**：用户可能滚回去再滚下来，靠"当前视口在长图里的位置"判断，
/// 已经截过的区间不再追加。
/// </item>
/// </list>
/// </summary>
public sealed class ScrollCaptureSession : IDisposable
{
    private const int PollMs = 90;
    private const int ProbeRows = 36;            // 探测条高度（只看这一条判断有没有在滚）
    private const int MinOverlap = 40;           // 相邻两屏至少要重叠这么多行才敢拼
    private const int MaxDocHeight = 20000;      // 拼出来最高 20000 像素

    private readonly int _x, _y, _w, _h;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    private ScreenFrame? _header;                // 固定页头（只留一份）
    private ScreenFrame? _footer;                // 固定页底（只留一份）
    private ScreenFrame? _body;                  // 内容区（长图主体）
    private ScreenFrame? _last;                  // 上一张稳定帧（整块区域）

    private int _headerH;
    private int _footerH;
    private int _viewTop;                        // 当前视口顶在 body 里的位置
    private int _appends;
    private int _expected;                       // 上一次的位移，用来收紧搜索
    private string _note = "";
    private bool _capped;
    private bool _stopped;

    /// <summary>有新内容进来（后台线程触发，界面自己切线程）。</summary>
    public event Action? Progress;

    /// <summary>马上要抓整块区域：控件可趁这几毫秒把自己藏起来，免得被截进图里。</summary>
    public event Action? BeforeGrab;

    /// <summary>整块区域抓完了，控件可以重新显示。</summary>
    public event Action? AfterGrab;

    /// <summary>探测条贴哪边（控件挡住上半部分时改成贴下边）。</summary>
    public bool ProbeAtBottom { get; set; }

    public int Width => _w;
    public int Height => _h;

    public string Status
    {
        get
        {
            lock (_gate)
            {
                var total = _headerH + (_body?.Height ?? 0) + _footerH;
                return _appends == 0
                    ? "滚动页面，开始截取"
                    : $"已接 {_appends} 屏 · 当前高度 {total} px";
            }
        }
    }

    public ScrollCaptureSession(int x, int y, int w, int h)
    {
        _x = x;
        _y = y;
        _w = w;
        _h = h;
    }

    public void Start() => _ = Task.Run(LoopAsync);

    /// <summary>用户点「完成」：停下，交出长图。</summary>
    public ScrollShot Finish()
    {
        _stopped = true;
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:119", __ex); }

        lock (_gate)
        {
            if (_body is null) return new ScrollShot { Note = "没有截到内容" };
            return new ScrollShot { Frame = Compose(), Appends = _appends, Note = _note };
        }
    }

    public void Cancel()
    {
        _stopped = true;
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:131", __ex); }
        lock (_gate) { _header = _footer = _body = _last = null; }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:137", __ex); }
        try { _cts.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:138", __ex); }
    }

    // ── 主循环 ─────────────────────────────────────────────────

    private async Task LoopAsync()
    {
        try
        {
            var first = ScreenCapture.Grab(_x, _y, _w, _h);
            if (first is null)
            {
                lock (_gate) { _note = "抓取这块区域失败"; }
                return;
            }

            lock (_gate)
            {
                _last = first;
                _body = Clone(first, 0, 0, _w, _h);
            }

            Notify();

            var probe = GrabProbe();

            while (!_stopped && !_cts.IsCancellationRequested)
            {
                await Task.Delay(PollMs, _cts.Token).ConfigureAwait(false);

                var p = GrabProbe();
                if (p is null) continue;
                if (Same(p, probe)) continue;                 // 这一条没变 = 页面没在滚

                probe = WaitProbeStable(p);

                BeforeGrab?.Invoke();
                var full = ScreenCapture.Grab(_x, _y, _w, _h);
                AfterGrab?.Invoke();

                if (full is not null) Process(full);

                probe = GrabProbe() ?? probe;
            }
        }
        catch (OperationCanceledException)
        {
            // 正常收尾
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏循环异常: " + ex);
            lock (_gate) { _note = "长截屏中断，详见日志"; }
        }
    }

    /// <summary>等探测条稳定（连续两次一样），最多等 1.2 秒。</summary>
    private ScreenFrame? WaitProbeStable(ScreenFrame prev)
    {
        var deadline = Environment.TickCount64 + 1200;

        while (!_stopped && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(70);
            var cur = GrabProbe();
            if (cur is null) continue;
            if (Same(cur, prev)) return cur;
            prev = cur;
        }

        return prev;
    }

    private ScreenFrame? GrabProbe()
    {
        var rows = Math.Min(ProbeRows, _h);
        var y = ProbeAtBottom ? _y + _h - rows : _y;
        return ScreenCapture.Grab(_x, y, _w, rows);
    }

    // ── 拼接 ───────────────────────────────────────────────────

    private void Process(ScreenFrame frame)
    {
        bool changed;
        string note;

        lock (_gate)
        {
            changed = Integrate(frame, out note);
            if (note.Length > 0) _note = note;
        }

        if (changed) Notify();
    }

    /// <summary>把新一帧并进长图。返回是否真的长高了。</summary>
    private bool Integrate(ScreenFrame frame, out string note)
    {
        note = "";

        var last = _last;
        if (last is null || _body is null)
        {
            _last = frame;
            return false;
        }

        if (frame.Width != last.Width || frame.Height != last.Height)
        {
            _last = frame;
            return false;
        }

        var h = frame.Height;

        // 没有真的滚动（只有光标闪、动画在动）—— 不动长图
        if (Same(last, frame))
        {
            _last = frame;
            return false;
        }

        if (_headerH == 0 && _footerH == 0)
        {
            var hh = CommonBand(last, frame, fromTop: true);
            var fh = CommonBand(last, frame, fromTop: false);

            // 判定出固定条带后，把长图重建成"只有内容区"，页头页底各留一份。
            // ⚠️ 这里**不能** return：body 是按 last 建的，frame 还没并进去，
            //    直接返回会把"第一次滚动露出来的内容"整块丢掉（实测发现少了一屏）。
            if ((hh > 0 || fh > 0) && h - hh - fh >= MinOverlap * 2)
            {
                _headerH = hh;
                _footerH = fh;
                _header = hh > 0 ? Clone(last, 0, 0, _w, hh) : null;
                _footer = fh > 0 ? Clone(last, 0, h - fh, _w, fh) : null;
                _body = Clone(last, 0, hh, _w, h - hh - fh);
                _viewTop = 0;
            }
        }

        var contentH = h - _headerH - _footerH;
        if (contentH < MinOverlap * 2)
        {
            _last = frame;
            return false;
        }

        // 往下滚（内容往上走）：last 的内容行 header+s 对上 frame 的内容行 header
        var down = FindShift(last, frame, _headerH, contentH, _expected);
        // 往上滚：反过来匹配
        var up = down > 0 ? 0 : FindShift(frame, last, _headerH, contentH, _expected);

        if (down <= 0 && up <= 0)
        {
            _last = frame;
            return false;                      // 对不上就不动长图，避免把错位的内容拼进去
        }

        var shift = down > 0 ? down : -up;
        var newTop = _viewTop + shift;
        var docH = _body.Height;

        // 视口完全落在已截区间内 → 只是滚回去看了看，不追加
        if (newTop >= 0 && newTop + contentH <= docH)
        {
            _viewTop = newTop;
            _expected = Math.Abs(shift);
            _last = frame;
            return false;
        }

        var grew = false;

        if (shift > 0)
        {
            var need = newTop + contentH - docH;
            if (need > 0)
            {
                if (docH + need > MaxDocHeight)
                {
                    need = Math.Max(0, MaxDocHeight - docH);
                    _capped = true;
                }

                if (need > 0)
                {
                    var srcRow = contentH - need;
                    if (srcRow < 0) need = 0;
                    else
                    {
                        _body = AppendRows(_body, frame, _headerH + srcRow, need);
                        grew = true;
                    }
                }
            }
        }
        else if (shift < 0)
        {
            var need = -newTop;
            if (need > 0)
            {
                if (docH + need > MaxDocHeight)
                {
                    need = Math.Max(0, MaxDocHeight - docH);
                    _capped = true;
                }

                if (need > 0)
                {
                    _body = PrependRows(_body, frame, _headerH, need);
                    newTop += need;
                    grew = true;
                }
            }
        }

        _viewTop = Math.Max(0, newTop);
        _expected = Math.Abs(shift);
        _last = frame;

        if (grew)
        {
            _appends++;
            _note = _capped ? "已达到高度上限" : "";
        }

        return grew;
    }

    /// <summary>两帧里位置相同、内容也相同的顶端（或底端）连续行数 = 固定条带高度。</summary>
    private int CommonBand(ScreenFrame a, ScreenFrame b, bool fromTop)
    {
        var limit = Math.Min(a.Height / 4, 360);
        var count = 0;

        for (var i = 0; i < limit; i++)
        {
            var row = fromTop ? i : a.Height - 1 - i;
            if (row < 0) break;
            if (!RowSimilar(a, row, b, row)) break;
            count++;
        }

        return count;
    }

    private ScreenFrame Compose()
    {
        var headerH = _header?.Height ?? 0;
        var footerH = _footer?.Height ?? 0;
        var bodyH = _body?.Height ?? 0;
        var total = headerH + bodyH + footerH;

        var stride = _w * 4;
        var bgra = new byte[Math.Max(1, total) * stride];
        var at = 0;

        if (_header is not null)
        {
            Buffer.BlockCopy(_header.Bgra, 0, bgra, at, headerH * stride);
            at += headerH * stride;
        }

        if (_body is not null)
        {
            Buffer.BlockCopy(_body.Bgra, 0, bgra, at, bodyH * stride);
            at += bodyH * stride;
        }

        if (_footer is not null && at + footerH * stride <= bgra.Length)
            Buffer.BlockCopy(_footer.Bgra, 0, bgra, at, footerH * stride);

        var note = _note;
        if (note.Length == 0)
            note = _appends == 0 ? "长截屏：没有截到滚动内容" : $"长截屏：接了 {_appends} 屏，{_w} × {total}";

        return new ScreenFrame { Bgra = bgra, Width = _w, Height = total, X = _x, Y = _y };
    }

    /// <summary>预览缩略图（控件显示用；不生成整张大图，免得每次拼接都卡）。</summary>
    public (byte[] Bgra, int Width, int Height)? Thumbnail(int maxW = 200, int maxH = 140)
    {
        lock (_gate)
        {
            var headerH = _header?.Height ?? 0;
            var footerH = _footer?.Height ?? 0;
            var bodyH = _body?.Height ?? 0;
            var total = headerH + bodyH + footerH;
            if (total <= 0) return null;

            var scale = Math.Min(maxW / (double)_w, maxH / (double)total);
            var tw = Math.Max(1, (int)Math.Round(_w * scale));
            var th = Math.Max(1, (int)Math.Round(total * scale));

            var stride = _w * 4;
            var outStride = tw * 4;
            var bgra = new byte[outStride * th];

            for (var ty = 0; ty < th; ty++)
            {
                var gy = Math.Min(total - 1, ty * total / th);

                byte[] src;
                int srcRow;

                if (gy < headerH)
                {
                    src = _header!.Bgra;
                    srcRow = gy;
                }
                else if (gy < headerH + bodyH)
                {
                    src = _body!.Bgra;
                    srcRow = gy - headerH;
                }
                else
                {
                    if (_footer is null) break;
                    src = _footer.Bgra;
                    srcRow = gy - headerH - bodyH;
                }

                var dstRow = ty * outStride;
                for (var tx = 0; tx < tw; tx++)
                {
                    var gx = Math.Min(_w - 1, tx * _w / tw);
                    var si = srcRow * stride + gx * 4;
                    var di = dstRow + tx * 4;
                    if (si + 3 >= src.Length) continue;
                    bgra[di] = src[si];
                    bgra[di + 1] = src[si + 1];
                    bgra[di + 2] = src[si + 2];
                    bgra[di + 3] = 255;
                }
            }

            return (bgra, tw, th);
        }
    }

    private void Notify()
    {
        try { Progress?.Invoke(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:482", __ex); }
    }

    // ── 像素工具 ───────────────────────────────────────────────

    private static ScreenFrame AppendRows(ScreenFrame body, ScreenFrame frame, int srcRow, int rows)
    {
        var stride = body.Width * 4;
        var bgra = new byte[(body.Height + rows) * stride];
        Buffer.BlockCopy(body.Bgra, 0, bgra, 0, body.Height * stride);
        Buffer.BlockCopy(frame.Bgra, srcRow * stride, bgra, body.Height * stride, rows * stride);
        return new ScreenFrame { Bgra = bgra, Width = body.Width, Height = body.Height + rows, X = body.X, Y = body.Y };
    }

    private static ScreenFrame PrependRows(ScreenFrame body, ScreenFrame frame, int srcRow, int rows)
    {
        var stride = body.Width * 4;
        var bgra = new byte[(body.Height + rows) * stride];
        Buffer.BlockCopy(frame.Bgra, srcRow * stride, bgra, 0, rows * stride);
        Buffer.BlockCopy(body.Bgra, 0, bgra, rows * stride, body.Height * stride);
        return new ScreenFrame { Bgra = bgra, Width = body.Width, Height = body.Height + rows, X = body.X, Y = body.Y };
    }

    private static ScreenFrame Clone(ScreenFrame src, int x, int y, int w, int h)
    {
        var stride = src.Width * 4;
        var outStride = w * 4;
        var bgra = new byte[outStride * h];

        for (var row = 0; row < h; row++)
            Buffer.BlockCopy(src.Bgra, (y + row) * stride + x * 4, bgra, row * outStride, outStride);

        return new ScreenFrame { Bgra = bgra, Width = w, Height = h, X = src.X + x, Y = src.Y + y };
    }

    /// <summary>两帧是否基本相同（抽行抽列比，容许 0.3% 差异）。</summary>
    private static bool Same(ScreenFrame a, ScreenFrame b, double tolerance = 0.003)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;

        var stride = a.Width * 4;
        var step = Math.Max(1, a.Width / 640);
        long diff = 0, total = 0;

        for (var y = 0; y < a.Height; y += 6)
        {
            var rowBase = y * stride;
            for (var x = 0; x < a.Width; x += step * 2)
            {
                var i = rowBase + x * 4;
                total++;
                if (PixDiff(a.Bgra, i, b.Bgra, i)) diff++;
            }
        }

        return total > 0 && diff <= total * tolerance;
    }

    /// <summary>同一行在两帧里是否"看着一样"（跳过最右 24px 的滚动条，容许 1.5% 差异）。</summary>
    private static bool RowSimilar(ScreenFrame a, int rowA, ScreenFrame b, int rowB)
    {
        if (rowA < 0 || rowB < 0) return false;
        if (rowA >= a.Height || rowB >= b.Height) return false;
        if (a.Width != b.Width) return false;

        var stride = a.Width * 4;
        var limit = Math.Max(8, a.Width - 24);
        var ia = rowA * stride;
        var ib = rowB * stride;

        long diff = 0, total = 0;
        for (var x = 0; x < limit; x += 2)
        {
            total++;
            if (PixDiff(a.Bgra, ia + x * 4, b.Bgra, ib + x * 4)) diff++;
        }

        return total > 0 && diff * 1000 <= total * 15;
    }

    private static bool PixDiff(byte[] pa, int ia, byte[] pb, int ib)
    {
        if (ia + 2 >= pa.Length || ib + 2 >= pb.Length) return true;

        return Math.Abs(pa[ia] - pb[ib]) > 10
            || Math.Abs(pa[ia + 1] - pb[ib + 1]) > 10
            || Math.Abs(pa[ia + 2] - pb[ib + 2]) > 10;
    }

    /// <summary>
    /// 求 second 的内容相对 first 往上走了多少行（正数 = 往下滚了这么多行）。
    /// 只比内容区（已排除固定页头页底），按**最小像素差异**择优。
    /// </summary>
    private static int FindShift(ScreenFrame first, ScreenFrame second, int headerH, int contentH, int expected)
    {
        var maxShift = contentH - MinOverlap;
        if (maxShift <= 0) return 0;

        var span = Math.Max(24, expected / 3);
        var lo = expected > 0 ? Math.Max(1, expected - span) : 1;
        var hi = expected > 0 ? Math.Min(maxShift, expected + span) : maxShift;

        var best = Scan(first, second, headerH, contentH, lo, hi);
        if (best > 0) return best;

        return expected > 0 ? Scan(first, second, headerH, contentH, 1, maxShift) : 0;
    }

    private static int Scan(ScreenFrame first, ScreenFrame second, int headerH, int contentH, int lo, int hi)
    {
        var best = 0;
        var bestScore = 0.004;

        for (var s = lo; s <= hi; s++)
        {
            var len = contentH - s;
            if (len < MinOverlap) continue;

            var score = Mismatch(first, headerH + s, second, headerH, len);
            if (score > bestScore) continue;

            if (score < bestScore - 1e-6 || (score <= bestScore + 1e-6 && s > best))
            {
                bestScore = score;
                best = s;
            }
        }

        return best;
    }

    private static double Mismatch(ScreenFrame a, int rowA, ScreenFrame b, int rowB, int len)
    {
        const int samples = 24;
        var stride = a.Width * 4;
        var limit = Math.Max(8, a.Width - 24);
        var stepX = Math.Max(1, limit / 260);

        long diff = 0, total = 0;

        for (var k = 0; k < samples; k++)
        {
            var i = (int)((long)k * (len - 1) / (samples - 1));
            var ra = rowA + i;
            var rb = rowB + i;
            if (ra >= a.Height || rb >= b.Height) break;

            var ba = ra * stride;
            var bb = rb * stride;

            for (var x = 0; x < limit; x += stepX)
            {
                total++;
                if (PixDiff(a.Bgra, ba + x * 4, b.Bgra, bb + x * 4)) diff++;
            }
        }

        return total == 0 ? 1.0 : diff / (double)total;
    }
}
