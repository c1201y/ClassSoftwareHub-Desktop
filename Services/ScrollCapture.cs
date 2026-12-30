using System;
using System.Collections.Generic;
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
/// 自动长截屏（2026-12-28 重写）。
///
/// <para>
/// 和 2026-12-06 那版（用户自己滚 + 顶部 36 行探测条）的区别：**程序自己滚、自己等稳定、自己拼**。
/// 思路借鉴 ShareX 的 ScrollingCaptureManager（GPL-3.0，本项目同为 GPL-3.0），
/// 但抓帧走 <see cref="ScreenCapture.Grab"/>、输入注入走 SendInput，按本项目结构重写，没有搬它的代码。
/// </para>
///
/// <para>
/// 关键做法：
/// </para>
/// <list type="bullet">
/// <item>
/// 每次滚 3 格滚轮，等画面稳定（连续两帧基本一样）再抓。用户点「完成」立刻停；
/// 滚到页面底部（画面不再变化）自动停。
/// </item>
/// <item>
/// 每帧把「内容区」（去掉左右边缘、去掉上下不动条带）**逐行算哈希**，
/// 在所有可能位移里找「上一帧 content[s..] == 当前帧 content[..]」且不一致行数 ≤ 1.5% 的位移。
/// 不再用 24 行采样猜位移，相似行多也不容易拼错。
/// </item>
/// <item>
/// 上下固定条带（吸顶导航 / 底部状态栏 / 滚动条）按行哈希自动识别：
/// 顶部条带只在首屏留一份，底部条带每步按当前帧替换，只留最后一份。
/// </item>
/// <item>
/// 新内容按「新增行」单独存成条带，**结束时才一次性合成**；不再每接到一屏都把整张长图复制一遍（O(n²)）。
/// </item>
/// <item>
/// 高度与内存封顶：高度 ≤ 16000 px（编辑窗导出走 RenderTargetBitmap，超过 16384 有纹理上限风险），
/// 像素总量 ≤ 256 MB。
/// </item>
/// </list>
///
/// <para>
/// 已知局限：滚动依赖目标窗口处在前台、光标停在选区内收滚轮；部分自绘滚动 / 不响应滚轮的窗口滚不动，
/// 此时会停在首屏并提示。具体交互后续再打磨。
/// </para>
/// </summary>
public sealed class ScrollCaptureSession : IDisposable
{
    // ── 参数 ──────────────────────────────────────────────────
    private const int WheelNotches = 3;                 // 每次滚 3 格
    private const int ScrollSettleMs = 220;             // 发完滚轮先等界面动起来
    private const int SettleTimeoutMs = 1600;           // 等画面稳定最长 1.6 秒
    private const int SettleStepMs = 70;
    private const int InitialDelayMs = 280;             // 等框选层退场
    private const int MaxHeightPx = 16000;              // 高度上限（导出 1:1 渲染安全线）
    private const long MemoryBudgetBytes = 256L * 1024 * 1024;
    private const int MinOverlapRows = 16;              // 相邻两屏至少重叠这么多行才敢拼
    private const double SameRatioThreshold = 0.985;    // 整帧相似判定：允许 1.5% 行变化（光标闪烁、小动画）
    private const double MatchRatioThreshold = 0.985;   // 位移匹配：允许 1.5% 行不一致

    private readonly int _x, _y, _w, _h;
    private readonly IntPtr _target;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    // 文档 = 顶部固定条带 + 主体（按段存，结束时合成） + 底部固定条带（只留一份）
    private readonly List<byte[]> _strips = new();
    private byte[]? _headerRows;
    private byte[]? _footerRows;
    private int _headerH;
    private int _footerH;
    private int _bodyRows;
    private bool _bandsReady;

    private int _appends;
    private volatile bool _stopped;
    private string _note = "";

    // 光标：滚轮需要停在选区内；先存旧位置，结束后还回去
    private bool _cursorSaved;
    private POINT _savedCursor;

    /// <summary>有新内容进来（后台线程触发，界面自己切线程）。</summary>
    public event Action? Progress;

    /// <summary>马上要抓整块区域：控件可趁这几毫秒把自己藏起来，免得被截进图里。</summary>
    public event Action? BeforeGrab;

    /// <summary>整块区域抓完了，控件可以重新显示。</summary>
    public event Action? AfterGrab;

    public int Width => _w;
    public int Height => _h;

    public string Status
    {
        get
        {
            lock (_gate)
            {
                if (_note.Length > 0) return _note;
                if (_appends == 0) return "正在自动向下滚动…";
                var total = _headerH + _bodyRows + _footerH;
                return $"正在自动滚动 · 已接 {_appends} 屏 · 当前 {total} px";
            }
        }
    }

    public ScrollCaptureSession(int x, int y, int w, int h, IntPtr targetHwnd)
    {
        _x = x;
        _y = y;
        _w = w;
        _h = h;
        _target = targetHwnd;
    }

    public void Start() => _ = Task.Run(LoopAsync);

    /// <summary>用户点「完成」：停下，交出长图。</summary>
    public ScrollShot Finish()
    {
        _stopped = true;
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:119", __ex); }

        lock (_gate)
        {
            if (_strips.Count == 0 || _bodyRows <= 0)
                return new ScrollShot { Note = "没有截到内容" };

            var total = _headerH + _bodyRows + _footerH;
            var note = _note;
            if (note.Length == 0)
                note = _appends == 0 ? "长截屏：未滚动，仅首屏" : $"长截屏：已接 {_appends} 屏，{_w} × {total}";

            return new ScrollShot { Frame = Compose(), Appends = _appends, Note = note };
        }
    }

    public void Cancel()
    {
        _stopped = true;
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:131", __ex); }
        RestoreCursor();
        lock (_gate) { _strips.Clear(); _headerRows = null; _footerRows = null; _bodyRows = 0; }
    }

    public void Dispose()
    {
        _stopped = true;
        try { _cts.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:137", __ex); }
        RestoreCursor();
        try { _cts.Dispose(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:138", __ex); }
    }

    // ── 主循环 ─────────────────────────────────────────────────

    private async Task LoopAsync()
    {
        try
        {
            // 等框选层真正退场，否则首帧会把遮罩拍进去
            await Task.Delay(InitialDelayMs, _cts.Token).ConfigureAwait(false);

            ActivateTarget();
            SaveAndParkCursor();

            var prev = CaptureFrame();
            if (prev is null)
            {
                SetNote("抓取这块区域失败");
                return;
            }
            var prevHash = RowHashes(prev);

            lock (_gate)
            {
                _strips.Clear();
                _strips.Add(prev.Bgra);
                _bodyRows = prev.Height;
                _headerH = 0;
                _footerH = 0;
                _headerRows = null;
                _footerRows = null;
                _bandsReady = false;
            }
            Notify();

            var lastShift = 0;
            while (!_stopped && !_cts.IsCancellationRequested)
            {
                var cur = await ScrollOnceAndSettleAsync().ConfigureAwait(false);
                if (cur is null)
                {
                    SetNote("抓取画面失败，已停止");
                    return;
                }
                var curHash = RowHashes(cur);

                // 滚完页面没变化 = 到底了（或这窗口根本不响应滚轮）
                if (FramesSimilar(prevHash, curHash))
                {
                    SetNote(_appends == 0 ? "页面没有滚动" : "已到页面底部");
                    return;
                }

                bool done;
                lock (_gate)
                {
                    done = Integrate(prev, prevHash, cur, curHash, ref lastShift);
                }
                Notify();
                if (done) return;

                prev = cur;
                prevHash = curHash;
            }
        }
        catch (OperationCanceledException)
        {
            // 用户点完成 / 取消，正常收尾
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("长截屏循环异常: " + ex);
            SetNote("长截屏中断，详见日志");
        }
        finally
        {
            RestoreCursor();
            Notify();
        }
    }

    /// <summary>发一次滚轮，等画面稳定后返回最后抓到的一帧。</summary>
    private async Task<ScreenFrame?> ScrollOnceAndSettleAsync()
    {
        ParkCursor();
        SendWheelDown();
        await Task.Delay(ScrollSettleMs, _cts.Token).ConfigureAwait(false);

        ScreenFrame? prevShot = null;
        ulong[]? prevHash = null;
        var deadline = Environment.TickCount64 + SettleTimeoutMs;

        while (!_stopped && Environment.TickCount64 < deadline)
        {
            var f = CaptureFrame();
            if (f is not null)
            {
                var h = RowHashes(f);
                if (prevHash is not null && FramesSimilar(prevHash, h))
                    return f;                               // 连续两帧基本一致 = 动画停了
                prevShot = f;
                prevHash = h;
            }
            await Task.Delay(SettleStepMs, _cts.Token).ConfigureAwait(false);
        }

        return prevShot;                                // 超时用最后一帧（可能还在动，下一步拼接会兜底）
    }

    private ScreenFrame? CaptureFrame()
    {
        BeforeGrab?.Invoke();
        var frame = ScreenCapture.Grab(_x, _y, _w, _h);
        AfterGrab?.Invoke();
        return frame;
    }

    private void SetNote(string note)
    {
        lock (_gate) { _note = note; _stopped = true; }
        Notify();
    }

    // ── 拼接 ───────────────────────────────────────────────────

    /// <summary>把新一帧并进长图。返回 true 表示已到上限或拼不下去，循环该停。</summary>
    private bool Integrate(ScreenFrame prev, ulong[] prevHash, ScreenFrame cur, ulong[] curHash, ref int lastShift)
    {
        var H = cur.Height;
        var footer = CommonBand(prevHash, curHash, fromTop: false, H / 4);

        if (!_bandsReady)
        {
            var header = CommonBand(prevHash, curHash, fromTop: true, H / 4);
            _headerH = header;
            _footerH = footer;
            _headerRows = header > 0 ? CopyRows(prev, 0, header) : null;

            var bodyH = H - header - footer;
            if (bodyH <= 0)
            {
                _note = "选区内容太少，无法截取";
                return true;
            }

            // 首帧按「页头 / 主体 / 页脚」拆开重新铺底
            _strips.Clear();
            _strips.Add(CopyRows(prev, header, bodyH));
            _bodyRows = bodyH;
            _footerRows = footer > 0 ? CopyRows(cur, H - footer, footer) : null;
            _bandsReady = true;
        }
        else
        {
            // 底部条带可能后来才出现（例如滚动后才显示的底栏）：高度按本帧更新
            _footerH = footer;
            _footerRows = footer > 0 ? CopyRows(cur, H - footer, footer) : null;
        }

        var contentH = H - _headerH - _footerH;
        if (contentH < MinOverlapRows * 2)
        {
            _note = "选区内容太少，无法拼接";
            return true;
        }

        var shift = FindShift(prevHash, curHash, _headerH, _footerH, lastShift);
        if (shift <= 0)
        {
            _note = _appends == 0 ? "页面内容变化太快，无法拼接" : "后续画面无法拼接，长图可能不完整";
            return true;
        }

        // 高度 / 内存封顶
        var rowBudget = (int)Math.Min(int.MaxValue, Math.Min((long)MaxHeightPx, MemoryBudgetBytes / ((long)_w * 4)));
        var bodyLimit = Math.Max(0, rowBudget - _headerH - _footerH);
        var take = Math.Min(shift, Math.Max(0, bodyLimit - _bodyRows));
        if (take <= 0)
        {
            _note = "已达到高度上限";
            return true;
        }

        // 本帧新露出来的行：内容区最下面 shift 行
        var rowStart = _headerH + contentH - shift;
        _strips.Add(CopyRows(cur, rowStart, take));
        _bodyRows += take;
        _appends++;
        lastShift = shift;

        if (take < shift)
        {
            _note = "已达到高度上限";
            return true;
        }

        _note = "";
        return false;
    }

    /// <summary>两帧里位置相同、内容也相同的顶端（或底端）连续行数。</summary>
    private static int CommonBand(ulong[] a, ulong[] b, bool fromTop, int maxRows)
    {
        var H = a.Length;
        if (H == 0 || b.Length != H) return 0;
        var limit = Math.Min(maxRows, H / 4);
        var count = 0;

        for (var i = 0; i < limit; i++)
        {
            var row = fromTop ? i : H - 1 - i;
            if (a[row] != b[row]) break;
            count++;
        }

        return count;
    }

    /// <summary>
    /// 找位移：当前帧内容区的前 r 行 == 上一帧内容区的 s+r 行（r = 0..contentH-s-1）。
    /// 允许极小比例的不一致行（光标闪烁之类）。同分优先上次位移附近，其次保留更多重叠。
    /// </summary>
    private static int FindShift(ulong[] prev, ulong[] cur, int headerH, int footerH, int lastShift)
    {
        var H = cur.Length;
        var contentH = H - headerH - footerH;
        if (contentH < MinOverlapRows * 2) return 0;

        var maxShift = contentH - MinOverlapRows;
        var bestShift = 0;
        var bestScore = 0.0;

        var hasBand = lastShift > 0;
        var bandLo = (int)(lastShift * 0.6);
        var bandHi = (int)(lastShift * 1.5) + 4;

        for (var s = 1; s <= maxShift; s++)
        {
            var len = contentH - s;
            var allowed = (int)(len * (1.0 - MatchRatioThreshold));
            var mismatch = 0;

            for (var r = 0; r < len; r++)
            {
                if (prev[headerH + s + r] == cur[headerH + r]) continue;
                if (++mismatch > allowed) break;
            }

            if (mismatch > allowed) continue;

            var score = 1.0 - (double)mismatch / len;
            if (score > bestScore + 1e-9)
            {
                bestScore = score;
                bestShift = s;
            }
            else if (Math.Abs(score - bestScore) <= 1e-9)
            {
                var inBand = hasBand && s >= bandLo && s <= bandHi;
                var bestInBand = hasBand && bestShift >= bandLo && bestShift <= bandHi;
                if (inBand && !bestInBand) bestShift = s;
                else if (inBand == bestInBand && s < bestShift) bestShift = s;
            }
        }

        return bestScore >= MatchRatioThreshold ? bestShift : 0;
    }

    private static bool FramesSimilar(ulong[] a, ulong[] b)
    {
        if (a.Length != b.Length) return false;
        if (a.Length == 0) return true;

        var same = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i]) same++;
        }

        return (double)same / a.Length >= SameRatioThreshold;
    }

    /// <summary>逐行哈希（只算中间内容，左右各留边排除滚动条与固定侧栏）。</summary>
    private static ulong[] RowHashes(ScreenFrame f)
    {
        var stride = f.Width * 4;
        var margin = SideMargin(f.Width);
        var innerW = Math.Max(1, f.Width - margin * 2);
        var len = innerW * 4;
        var hashes = new ulong[f.Height];
        var src = f.Bgra;

        for (var y = 0; y < f.Height; y++)
        {
            var off = y * stride + margin * 4;
            var end = off + len;
            var end8 = off + (len & ~7);
            var h = 14695981039346656037UL;
            var i = off;
            while (i < end8)
            {
                h ^= System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(src.AsSpan(i, 8));
                h *= 1099511628211UL;
                i += 8;
            }
            while (i < end)
            {
                h ^= src[i];
                h *= 1099511628211UL;
                i++;
            }
            hashes[y] = h == 0 ? 1 : h;
        }

        return hashes;
    }

    /// <summary>左右各忽略多少物理像素：至少 40、约 5%，最多占宽四分之一（盖住滚动条与固定侧栏）。</summary>
    private static int SideMargin(int width)
        => Math.Clamp(width / 20, 40, Math.Max(40, width / 4));

    private static byte[] CopyRows(ScreenFrame f, int startRow, int rows)
    {
        var stride = f.Width * 4;
        var buf = new byte[rows * stride];
        if (rows <= 0) return buf;
        startRow = Math.Clamp(startRow, 0, Math.Max(0, f.Height - rows));
        Buffer.BlockCopy(f.Bgra, startRow * stride, buf, 0, rows * stride);
        return buf;
    }

    private ScreenFrame Compose()
    {
        var headerH = _headerRows is null ? 0 : _headerH;
        var footerH = _footerRows is null ? 0 : _footerH;
        var total = headerH + _bodyRows + footerH;
        var stride = _w * 4;
        var bgra = new byte[Math.Max(1, total) * stride];
        var at = 0;

        if (_headerRows is not null)
        {
            Buffer.BlockCopy(_headerRows, 0, bgra, at, _headerRows.Length);
            at += _headerRows.Length;
        }

        foreach (var strip in _strips)
        {
            var n = Math.Min(strip.Length, bgra.Length - at);
            if (n <= 0) break;
            Buffer.BlockCopy(strip, 0, bgra, at, n);
            at += n;
        }

        if (_footerRows is not null && at + _footerRows.Length <= bgra.Length)
        {
            Buffer.BlockCopy(_footerRows, 0, bgra, at, _footerRows.Length);
        }

        return new ScreenFrame { Bgra = bgra, Width = _w, Height = total, X = _x, Y = _y };
    }

    /// <summary>预览缩略图（控件显示用；不生成整张大图）。</summary>
    public (byte[] Bgra, int Width, int Height)? Thumbnail(int maxW = 200, int maxH = 140)
    {
        lock (_gate)
        {
            var headerH = _headerRows is null ? 0 : _headerH;
            var footerH = _footerRows is null ? 0 : _footerH;
            var total = headerH + _bodyRows + footerH;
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
                if (!ResolveRow(gy, headerH, out var src, out var srcRow)) continue;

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

    private bool ResolveRow(int gy, int headerH, out byte[] src, out int srcRow)
    {
        if (gy < headerH && _headerRows is not null)
        {
            src = _headerRows;
            srcRow = gy;
            return true;
        }

        var y = gy - headerH;
        var acc = 0;
        var stride = _w * 4;
        foreach (var strip in _strips)
        {
            var hgt = strip.Length / stride;
            if (y < acc + hgt)
            {
                src = strip;
                srcRow = y - acc;
                return true;
            }
            acc += hgt;
        }

        if (_footerRows is not null && y - acc >= 0 && y - acc < _footerH)
        {
            src = _footerRows;
            srcRow = y - acc;
            return true;
        }

        src = Array.Empty<byte>();
        srcRow = 0;
        return false;
    }

    private void Notify()
    {
        try { Progress?.Invoke(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:482", __ex); }
    }

    // ── 目标窗口 / 光标 / 滚轮 ─────────────────────────────────

    private void ActivateTarget()
    {
        try
        {
            if (_target == IntPtr.Zero || !IsWindow(_target)) return;
            if (GetForegroundWindow() == _target) return;

            // 前台锁偶尔会拒绝一次，再试一次；失败也继续（滚轮会落到当前前台窗口光标处）
            if (!SetForegroundWindow(_target))
                SetForegroundWindow(_target);

            var ok = GetForegroundWindow() == _target;
            ScreenCapture.Log("长截屏：目标窗口激活" + (ok ? "成功" : "失败，将在当前前台窗口滚动"));
        }
        catch (System.Exception __ex)
        {
            global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:ActivateTarget", __ex);
        }
    }

    private void SaveAndParkCursor()
    {
        try
        {
            if (_cursorSaved) return;
            if (GetCursorPos(out var p))
            {
                _savedCursor = p;
                _cursorSaved = true;
            }
            ParkCursor();
        }
        catch (System.Exception __ex)
        {
            global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:SaveAndParkCursor", __ex);
        }
    }

    private void ParkCursor()
    {
        if (!_cursorSaved) return;
        try { SetCursorPos(_x + _w / 2, _y + _h / 2); } catch { /* 光标挪不动不影响截取 */ }
    }

    private void RestoreCursor()
    {
        if (!_cursorSaved) return;
        _cursorSaved = false;
        try { SetCursorPos(_savedCursor.X, _savedCursor.Y); } catch { /* 还原失败只影响光标位置 */ }
    }

    private void SendWheelDown()
    {
        try
        {
            var input = new INPUT
            {
                type = InputMouse,
                mi = new MOUSEINPUT
                {
                    mouseData = unchecked((uint)(-WheelNotches * WheelDelta)),
                    dwFlags = MouseEventWheel,
                },
            };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }
        catch (System.Exception __ex)
        {
            global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ScrollCapture", "Services/ScrollCapture.cs:SendWheelDown", __ex);
        }
    }

    // ── Win32 ────────────────────────────────────────────────

    private const int InputMouse = 0;
    private const uint MouseEventWheel = 0x0800;
    private const int WheelDelta = 120;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);
}
