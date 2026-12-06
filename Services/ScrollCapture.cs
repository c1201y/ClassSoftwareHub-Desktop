using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>滚动截屏的结果。</summary>
public sealed class ScrollCaptureResult
{
    /// <summary>拼好的长图（窗口宽度 × 拼接高度）。失败时为 null。</summary>
    public ScreenFrame? Frame { get; init; }

    /// <summary>一共抓了几屏。</summary>
    public int Pages { get; init; }

    /// <summary>给用户看的一句话说明（进编辑窗状态栏）。</summary>
    public string Note { get; init; } = "";

    public bool Ok => Frame is not null;
}

/// <summary>
/// 长截屏（2026-12-06）：框一个**窗口**，模拟滚轮一屏一屏往下滚，再按重叠行拼成一张长图。
///
/// <para>
/// 思路照 ShareX 的滚动截屏，但有三处是本项目自己的决定：
/// </para>
/// <list type="number">
/// <item>
/// **只做窗口级**，不做任意矩形。任意区域没法模拟滚动 —— 滚动消息总得有个能滚的窗口去接。
/// </item>
/// <item>
/// **判"滚完"用画面不再变化，不用距离**。发一次滚轮，等到连续两次抓图完全一致才算稳定，
/// 再拿它跟上一屏比：一样就是到底了。这样带惯性动画的应用（浏览器、资源管理器）不会截到中间态。
/// </item>
/// <item>
/// **先算"贴边不动"的头部和底部，再拼**。浏览器有固定页头、资源管理器有状态栏，
/// 这些行每屏都在同一个位置、内容一模一样；如果直接按重叠拼，它们会在长图里重复出现。
/// 这里先在所有帧上求「顶端共同前缀」和「底端共同后缀」，把它们各留一份，只拼中间的内容区。
/// </item>
/// </list>
///
/// <para>
/// ⚠️ 两大前提，做不到就没法长截：① 窗口里得有可滚的内容；② 滚动是**应用自己**实现的
/// （滚轮消息能被接住）。视频播放器、图片查看器、游戏里没有可滚内容，会如实退化成一张普通截图。
/// </para>
/// </summary>
public static class ScrollCapture
{
    private const int WheelNotch = 120;          // 一个滚轮刻度
    private const int ScrollNotches = 3;         // 每次滚 3 格（约 300 物理像素，留足够重叠）
    private const int TopNotches = 8;            // 回顶时每次滚 8 格，快一点
    private const int TopRounds = 24;            // 回顶最多 24 次（8 格 × 24 ≈ 19200 像素）
    private const int MinOverlap = 48;           // 两屏至少要有 48 行重叠才敢拼
    private const int MaxPages = 40;             // 最多 40 屏
    private const int MaxHeight = 16000;         // 拼出来最高 16000 像素（再高编辑器/图片解码都吃力）
    private const int SettleTimeoutMs = 1600;    // 等画面稳定的上限
    private const int PollMs = 70;

    public static Task<ScrollCaptureResult> RunAsync(IntPtr hwnd, int x, int y, int w, int h)
        => Task.Run(() => Run(hwnd, x, y, w, h));

    private static ScrollCaptureResult Run(IntPtr hwnd, int x, int y, int w, int h)
    {
        var frames = new List<ScreenFrame>();
        var note = "";

        GetCursorPos(out var savedCursor);

        try
        {
            if (hwnd != IntPtr.Zero)
            {
                try { SetForegroundWindow(hwnd); } catch { }
                Thread.Sleep(180);                   // 让窗口先真正到前台，滚轮才滚得动
            }

            SetCursorPos(x + w / 2, y + h / 2);       // 滚轮发给"光标底下"的窗口
            Thread.Sleep(90);

            // ── 1. 先回顶：从当前滚到的位置开始截，上面那段就永远拿不到了 ──
            var top = GrabStable(x, y, w, h);
            if (top is null) return Fail("抓取窗口失败");

            for (var i = 0; i < TopRounds; i++)
            {
                Wheel(TopNotches);
                var next = GrabStable(x, y, w, h);
                if (next is null) break;
                if (SamePixels(next, top, 0.003)) break;      // 滚不动了 = 已经在顶部
                top = next;
            }

            frames.Add(top);

            // ── 2. 一屏一屏往下 ──
            var reachedBottom = false;
            var aborted = false;
            while (frames.Count < MaxPages)
            {
                Wheel(-ScrollNotches);
                var next = GrabStable(x, y, w, h);
                if (next is null) break;

                if (SamePixels(next, frames[^1], 0.003))
                {
                    // 画面不再变化有两种可能：真的滚到底了，或者窗口被最小化/切走了。
                    // ⚠️ 后者不区分的话，会把"窗口没了"当成"到底了"，交出一张莫名其妙的图
                    //   （2026-12-06 实测：目标窗口被最小化，抓到的是它后面的桌面，被判成到底）。
                    if (hwnd != IntPtr.Zero && (!IsWindowVisible(hwnd) || IsIconic(hwnd)))
                    {
                        aborted = true;
                        break;
                    }

                    reachedBottom = true;
                    break;
                }

                frames.Add(next);
                if (frames.Count * Math.Max(1, h) > MaxHeight) break;
            }

            // ── 3. 拼起来 ──
            var (stitched, pages, stitchNote) = Stitch(frames);
            if (stitched is null) return Fail("拼接失败：没有可用的画面");

            note = stitchNote;
            if (aborted) note = "窗口被最小化或切走了，长截屏提前结束：" + note;
            else if (!reachedBottom && frames.Count >= MaxPages)
                note += $"（已到 {MaxPages} 屏上限，还没滚到底）";

#if DEBUG
            DumpForDebug(stitched);
#endif

            ScreenCapture.Log(
                $"长截屏：{pages} 屏 → {stitched.Width}x{stitched.Height}（{note}）");

            return new ScrollCaptureResult { Frame = stitched, Pages = pages, Note = note };
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏失败: " + ex);
            return Fail("长截屏失败，详见日志");
        }
        finally
        {
            try { SetCursorPos(savedCursor.X, savedCursor.Y); } catch { }
        }
    }

    private static ScrollCaptureResult Fail(string note)
        => new() { Frame = null, Note = note };

    // ── 抓图：等到画面不再变化 ──────────────────────────────────

    /// <summary>
    /// 抓一块区域，并且**等到它稳定**（连续两次抓图完全一致）再交出来。
    ///
    /// <para>
    /// 为什么不能"抓一张就完事"：滚轮在浏览器里是带惯性/平滑动画的，
    /// 滚完立刻抓会抓到动画中间态，拼出来的长图会有一道错位的缝。
    /// </para>
    /// <para>
    /// 超时（比如有光标一直闪、有进度条在跑）就交最后一张 —— 宁可差一点，也不要卡死。
    /// </para>
    /// </summary>
    private static ScreenFrame? GrabStable(int x, int y, int w, int h)
    {
        var prev = ScreenCapture.Grab(x, y, w, h);
        if (prev is null) return null;

        var deadline = Environment.TickCount64 + SettleTimeoutMs;
        var equalStreak = 0;

        while (Environment.TickCount64 < deadline)
        {
            Thread.Sleep(PollMs);
            var cur = ScreenCapture.Grab(x, y, w, h);
            if (cur is null) continue;

            if (SamePixels(cur, prev))
            {
                equalStreak++;
                if (equalStreak >= 2) return cur;      // 连续两次一致，认为真的停了
            }
            else
            {
                equalStreak = 0;
            }

            prev = cur;
        }

        return prev;
    }

    /// <summary>两张帧的像素是否基本相同（允许 <paramref name="tolerance"/> 比例的差异）。</summary>
    private static bool SamePixels(ScreenFrame a, ScreenFrame b, double tolerance = 0.0)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;

        if (tolerance <= 0)
        {
            if (a.Bgra.Length != b.Bgra.Length) return false;
            return new ReadOnlySpan<byte>(a.Bgra).SequenceEqual(new ReadOnlySpan<byte>(b.Bgra));
        }

        var stride = a.Width * 4;
        var step = Math.Max(1, a.Width / 960);
        long diff = 0, total = 0;

        for (var y = 0; y < a.Height; y += 8)
        {
            var baseA = y * stride;
            for (var x = 0; x < a.Width; x += step * 2)
            {
                var ia = baseA + x * 4;
                total++;
                if (PixDiff(a.Bgra, ia, b.Bgra, ia)) diff++;
            }
        }

        return total > 0 && diff * 1000 <= (long)(total * tolerance * 1000);
    }

    /// <summary>同一行在两个帧里是否"看着一样"（允许极少数像素不同）。</summary>
    ///
    /// <remarks>
    /// ⚠️ 原来这里要求逐字节完全相等，结果**带滚动条的窗口一律拼不上**（2026-12-06 实测）：
    /// 滑块每帧都在同一个位置上下移动，只要它占的那十几个像素变了，
    /// 整行就不相等 —— 哪怕其余 1900 个像素一模一样。
    /// 现在改成：跳过最右 24 像素（滚动条常驻区），按每两个像素抽一个比较，
    /// 允许 1.5% 的像素有差异。
    /// </remarks>
    private static bool RowEqual(ScreenFrame a, int rowA, ScreenFrame b, int rowB)
    {
        if (rowA < 0 || rowB < 0) return false;
        if (rowA >= a.Height || rowB >= b.Height) return false;
        if (a.Width != b.Width) return false;

        var stride = a.Width * 4;
        if ((long)rowA * stride + stride > a.Bgra.Length) return false;
        if ((long)rowB * stride + stride > b.Bgra.Length) return false;

        var limit = Math.Max(8, a.Width - 24);          // 右侧留出滚动条
        var ia = rowA * stride;
        var ib = rowB * stride;

        long diff = 0, total = 0;
        for (var x = 0; x < limit; x += 2)
        {
            total++;
            if (PixDiff(a.Bgra, ia + x * 4, b.Bgra, ib + x * 4)) diff++;
        }

        return total > 0 && diff * 1000 <= total * 15;   // 1.5%
    }

    private static bool PixDiff(byte[] pa, int ia, byte[] pb, int ib)
    {
        if (ia + 2 >= pa.Length || ib + 2 >= pb.Length) return true;

        return Math.Abs(pa[ia] - pb[ib]) > 10
            || Math.Abs(pa[ia + 1] - pb[ib + 1]) > 10
            || Math.Abs(pa[ia + 2] - pb[ib + 2]) > 10;
    }

    // ── 拼接 ───────────────────────────────────────────────────

    private static (ScreenFrame? Stitched, int Pages, string Note) Stitch(List<ScreenFrame> frames)
    {
        if (frames.Count == 0) return (null, 0, "没有抓到画面");

        var first = frames[0];
        var w = first.Width;
        var h = first.Height;
        var stride = w * 4;

        // 所有帧高度一致（同一块区域重抓），取最小值兜底
        foreach (var f in frames) h = Math.Min(h, f.Height);

        if (frames.Count == 1)
        {
            var single = Clone(frames[0], 0, 0, w, h);
            return (single, 1, "这个窗口没有可滚动的内容，已按普通截图处理");
        }

        // ① 顶端共同前缀：每屏都在同一位置、内容一样的行（浏览器的固定页头）
        var header = CommonBand(frames, w, h, stride, fromTop: true);
        // ② 底端共同后缀：同理（资源管理器/网页的固定底栏）
        var footer = CommonBand(frames, w, h, stride, fromTop: false);

        var content = h - header - footer;
        if (content < MinOverlap * 2)
        {
            var clipped = Clone(first, 0, 0, w, h);
            return (clipped, 1, "可滚动区域太小，已按普通截图处理");
        }

        // ③ 逐对求"这一屏比上一屏往下走了多少行"，再把新增的行接上去
        var appended = new List<(ScreenFrame Frame, int StartRow, int Count)>();
        var failedAt = 0;
        var expected = 0;                              // 上一屏走了多少行：滚轮一格走多远是稳定的

        for (var i = 1; i < frames.Count; i++)
        {
            var a = frames[i - 1];
            var b = frames[i];
            var shift = FindShift(a, b, header, content, expected);

            if (shift <= 0)
            {
                ScreenCapture.Log($"长截屏：第 {i + 1} 屏对不上（header={header} content={content} footer={footer}）");
                failedAt = i;
                break;
            }

            ScreenCapture.Log($"长截屏：第 {i + 1} 屏位移 {shift} 行");
            expected = expected == 0 ? shift : (expected * 2 + shift) / 3;   // 平滑一下

            appended.Add((b, header + content - shift, shift));
        }

        if (appended.Count == 0)
        {
            var clipped = Clone(first, 0, 0, w, h);
            return (clipped, 1, "没能对齐相邻两屏，已按普通截图处理");
        }

        var total = header + content + footer;
        foreach (var (_, _, count) in appended) total += count;

        var capped = false;
        if (total > MaxHeight)
        {
            capped = true;
            total = MaxHeight;
        }

        var bgra = new byte[total * stride];
        var at = 0;

        // 头部（只留一份）
        if (header > 0)
        {
            Buffer.BlockCopy(first.Bgra, 0, bgra, at, header * stride);
            at += header * stride;
        }

        // 第一屏的内容区
        var copyRows = Math.Min(content, total - header);
        Buffer.BlockCopy(first.Bgra, header * stride, bgra, at, copyRows * stride);
        at += copyRows * stride;

        // 每屏新增的行
        foreach (var (frame, startRow, count) in appended)
        {
            if (at >= total * stride) { capped = true; break; }

            var rows = Math.Min(count, (total * stride - at) / stride);
            if (rows <= 0) { capped = true; break; }
            if (startRow + rows > frame.Height) rows = frame.Height - startRow;

            Buffer.BlockCopy(frame.Bgra, startRow * stride, bgra, at, rows * stride);
            at += rows * stride;
        }

        // 底部（只留一份）
        if (footer > 0 && at + footer * stride <= bgra.Length)
            Buffer.BlockCopy(first.Bgra, (h - footer) * stride, bgra, at, footer * stride);

        var stitched = new ScreenFrame
        {
            Bgra = bgra,
            Width = w,
            Height = total,
            X = first.X,
            Y = first.Y,
        };

        var pages = appended.Count + 1;
        var note = $"长截屏：{pages} 屏拼成一张，{w} × {total}";

        if (failedAt > 0) note += $"（第 {failedAt + 1} 屏没对齐，已保留前 {failedAt} 屏）";
        if (capped) note += "（已达高度上限，到此为止）";

        return (stitched, pages, note);
    }

    /// <summary>
    /// 求所有帧在顶端（或底端）**完全相同**的行数，最多到高度的 1/3。
    ///
    /// <para>
    /// 这是"固定条带"的判据：一屏一屏滚的时候，只有页头/底栏这种不跟着内容走的区域
    /// 才会在每一帧的同一位置保持一模一样。纯色区域（比如大块留白）也会被判进来，
    /// 但那没关系 —— 纯色行重复与否肉眼看不出来，留一份反而更干净。
    /// </para>
    /// </summary>
    private static int CommonBand(List<ScreenFrame> frames, int w, int h, int stride, bool fromTop)
    {
        var limit = Math.Min(h / 3, 420);
        var count = 0;

        for (var i = 0; i < limit; i++)
        {
            var row = fromTop ? i : h - 1 - i;
            if (row < 0 || row >= h) break;

            var ok = true;
            for (var f = 1; f < frames.Count; f++)
            {
                if (!RowEqual(frames[0], row, frames[f], row)) { ok = false; break; }
            }

            if (!ok) break;
            count++;
        }

        return count;
    }

    /// <summary>
    /// 求第二屏相对第一屏往下走了多少行（= 第一屏顶部有多少行被滚出去了）。
    ///
    /// <para>
    /// 只在**内容区**里比对（页头/底栏已经排除）。判据：对候选位移 s，
    /// 看 A 的 [header+s, header+s+len) 与 B 的 [header, header+len) 有多少像素不同，
    /// 取**差异最小**的那个 s。
    /// </para>
    /// <para>
    /// ⚠️ 这里不能"第一个对上就收"（2026-12-06 实测踩过）：正文里要是有大量长得一样的行
    /// （编号列表、表格、重复的条目），挑错一屏位移就是漏行或多行。实测 600 行带编号的文本里
    /// 出现了 025 → 036 这种跳行。所以改成打分：差异最小者胜，差距相同再参考上一屏的位移。
    /// </para>
    /// </summary>
    private static int FindShift(ScreenFrame a, ScreenFrame b, int header, int content, int expected)
    {
        var maxShift = content - MinOverlap;
        if (maxShift <= 0) return 0;

        // 有上一屏的位移时，先在这个范围里找 —— 滚轮一格走多远是稳定的，
        // 把搜索范围收紧能挡掉"重复行"造成的误判。
        var span = Math.Max(24, expected / 3);
        var lo = expected > 0 ? Math.Max(1, expected - span) : 1;
        var hi = expected > 0 ? Math.Min(maxShift, expected + span) : maxShift;

        var best = Scan(a, b, header, content, lo, hi);
        if (best > 0) return best;

        // 范围里没有（比如这一屏正好被"到底"截断、或者滚动距离突变），再全局找一次
        return expected > 0 ? Scan(a, b, header, content, 1, maxShift) : 0;
    }

    private static int Scan(ScreenFrame a, ScreenFrame b, int header, int content, int lo, int hi)
    {
        var best = 0;
        var bestScore = 1.0;

        for (var s = lo; s <= hi; s++)
        {
            var len = content - s;
            if (len < MinOverlap) continue;

            var score = Mismatch(a, header + s, b, header, len);
            if (score > 0.004) continue;               // 差异超过 0.4% 直接不算候选

            // 差异更小者胜；差异相同就取走得远一点的（多截内容，少留重复）
            if (score < bestScore - 1e-6 || (score <= bestScore + 1e-6 && s > best))
            {
                bestScore = score;
                best = s;
            }
        }

        return best;
    }

    /// <summary>两块区域（起点不同、长度 len 行）里有多少比例的像素不一样。</summary>
    private static double Mismatch(ScreenFrame a, int rowA, ScreenFrame b, int rowB, int len)
    {
        const int samples = 32;
        var stride = a.Width * 4;
        var limit = Math.Max(8, a.Width - 24);
        var stepX = Math.Max(1, limit / 320);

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

    private static ScreenFrame Clone(ScreenFrame src, int x, int y, int w, int h)
    {
        var stride = src.Width * 4;
        var outStride = w * 4;
        var bgra = new byte[outStride * h];

        for (var row = 0; row < h; row++)
            Buffer.BlockCopy(src.Bgra, (y + row) * stride + x * 4, bgra, row * outStride, outStride);

        return new ScreenFrame { Bgra = bgra, Width = w, Height = h, X = src.X + x, Y = src.Y + y };
    }

#if DEBUG
    /// <summary>
    /// 把拼好的长图存一份到临时目录（仅 Debug 构建）。
    /// 拼得对不对得看原图才判断得出来 —— 编辑窗里缩放/滚动过，看不出接缝。
    /// </summary>
    private static void DumpForDebug(ScreenFrame frame)
    {
        try
        {
            var bmp = ScreenCapture.ToBmp(frame);
            if (bmp is null) return;

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csh-scroll-last.bmp");
            System.IO.File.WriteAllBytes(path, bmp);
            ScreenCapture.Log("长截屏：调试用长图已存 " + path);
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏：调试存图失败 " + ex.Message);
        }
    }
#endif


    // ── 滚轮 ───────────────────────────────────────────────────

    /// <summary>往光标底下的窗口发滚轮。正数往上、负数往下。</summary>
    private static void Wheel(int notches)
    {
        var delta = notches > 0 ? WheelNotch : -WheelNotch;
        var times = Math.Abs(notches);

        for (var i = 0; i < times; i++)
        {
            mouse_event(MouseEventWheel, 0, 0, delta, UIntPtr.Zero);
            Thread.Sleep(26);                          // 别把一长串消息挤成一次
        }
    }

    private const uint MouseEventWheel = 0x0800;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, int dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }
}
