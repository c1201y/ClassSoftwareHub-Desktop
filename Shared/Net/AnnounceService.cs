using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Views;
using ClassSoftwareHub.Shared;
using ClassSoftwareHub.Shared.Backend;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 教室喊话：后台轻轮询后端的 <c>/api/announce/poll</c>，
/// 收到就弹全屏喊话窗。
///
/// <para>
/// 语义对齐设计稿 <c>docs/教室喊话功能设计.md</c>（Win7 版同源实现，后端为同一个 csh-api）：
/// 手机/电脑浏览器输入本机 6 位配对码 → 服务端暂存一条消息 → 本机轮询取走 → 全屏大字展示。
/// 本机平时零存在：不弹窗、不占前台，只有收到喊话才亮。
/// </para>
///
/// <para>
/// 轮询纪律：
/// <list type="bullet">
///   <item>间隔取设置值（默认 30 秒），每轮 ±20% 抖动 —— 避免一批教室机同拍打服务器；</item>
///   <item>连续失败按 ×2 退避（15/30/60/120 秒封顶），拿到任何 HTTP 回应即复位；</item>
///   <item>喊话窗正开着（正在播报）时本轮跳过 —— 播报期间再拉一条只会互相覆盖；</item>
///   <item>多入口回退复用 <see cref="ShellConfig.OrderedSubmitEndpoints"/>（与投稿同一套域名清单与"记住上次成功"机制）。</item>
/// </list>
/// </para>
///
/// <para>
/// ⛔ 日志只记 id / 长度 / 有无署名，<b>不记正文</b> —— 教室机日志学生可能翻得到（设计稿 5.2 节的隐私口径）。
/// </para>
/// </summary>
public static class AnnounceService
{
    /// <summary>单个入口的超时（与投稿一致：超时就换下一个入口，别让用户干等）。</summary>
    private static readonly HttpClient Http = SharedHost.CreateApiClient(10);

    /// <summary>
    /// 轮询专用客户端。
    /// <para>
    /// 在线状态依赖这一条链路：服务端 ann-poll 单次实测 2.8–6.0 秒（封禁查询、配置读取、
    /// 注册表与消息两次存储读取）。原先的超时 6 秒正好落在该分布上沿，抖动一次即判整轮失败，
    /// 随后按 15/30/60/120 秒退避，心跳变得稀疏，管理端在线窗口内看不到设备。
    /// </para>
    /// <para>
    /// 放宽到 12 秒：正常抖动不再被当作断网；仍保留「超时就换下一个入口」的行为，
    /// 单轮最坏耗时由入口数量决定，不会无限等待。
    /// </para>
    /// </summary>
    private static readonly HttpClient PollHttp = SharedHost.CreateApiClient(12);

    private static readonly object Gate = new();

    // ── 配对码 ────────────────────────────────────────────────────────────────

    private static string? _pairCode;

    /// <summary>
    /// 本机配对码：一台机器固定一个 6 位数字，跨版本覆盖安装、换 Windows 账户都不变（2026-12-28）。
    ///
    /// <para>
    /// 取值顺序：
    /// <list type="number">
    ///   <item>机器级文件 <c>%PROGRAMDATA%\ClassSoftwareHub\pair-code.txt</c> —— 全机共用，跨版本/跨账户；</item>
    ///   <item>用户数据目录的 <c>pair-code.txt</c>（写不进 ProgramData 时的退路，正常升级也会保留）；</item>
    ///   <item>本次启动之前就有的 <c>device-id.txt</c> → 继续用旧版公式算（老机器升级保持原配对码，不用重配）；</item>
    ///   <item>其余（全新机器 / 数据目录被清）→ 用硬件标识 <see cref="DeviceIdentity.Value"/> 派生，
    ///         同一台机器重装或还原后仍得到同一个码。</item>
    /// </list>
    /// 算出后立即写盘，之后只读不算。⛔ 改动旧公式会让已配对机器全部失联，非必要不动。
    /// </para>
    /// </summary>
    public static string MyPairCode => _pairCode ??= ResolvePairCode();

    private static string ResolvePairCode()
    {
        foreach (var path in PairCodeFiles())
        {
            if (TryReadPairCode(path, out var saved)) return saved;
        }

        var legacy = TryLegacyPairCode();
        var code = legacy ?? DerivePairCode(DeviceIdentity.Value);
        SavePairCode(code);
        AppLog.Step("announce", $"本机配对码已固定｜来源={(legacy is null ? "硬件标识" : "沿用旧设备指纹")}｜值={code}");
        return code;
    }

    /// <summary>机器级在前、用户级在后；两处都放一份，机器级写不进去时（受限账户）用户级兜底。</summary>
    private static IEnumerable<string> PairCodeFiles()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrEmpty(programData))
            yield return Path.Combine(programData, "ClassSoftwareHub", "pair-code.txt");
        yield return Path.Combine(AppPaths.DataDir, "pair-code.txt");
    }

    private static bool TryReadPairCode(string path, out string code)
    {
        code = "";
        try
        {
            if (!File.Exists(path)) return false;
            var text = File.ReadAllText(path).Trim();
            if (!IsValidPairCode(text)) return false;
            code = text;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Swallow("announce", "配对码读取 " + path, ex);
            return false;
        }
    }

    /// <summary>
    /// 旧版公式：<c>DerivePairCode(DeviceFingerprint.Value)</c>。
    /// 只在 <c>device-id.txt</c> 是本次进程启动前就存在的时候沿用 —— 本次启动才生成的文件
    /// 说明数据目录被清过，按旧公式会随每次清空换一个新码，必须改用硬件标识。
    /// </summary>
    private static string? TryLegacyPairCode()
    {
        try
        {
            var idFile = Path.Combine(AppPaths.DataDir, "device-id.txt");
            if (!File.Exists(idFile)) return null;

            DateTime? started = null;
            try { started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(); }
            catch (Exception ex) { AppLog.Swallow("announce", "配对码读取进程启动时间", ex); }

            if (started is not null && File.GetLastWriteTimeUtc(idFile) >= started.Value) return null;
            return DerivePairCode(DeviceFingerprint.Value);
        }
        catch (Exception ex)
        {
            AppLog.Swallow("announce", "配对码读取旧设备标识", ex);
            return null;
        }
    }

    private static void SavePairCode(string code)
    {
        foreach (var path in PairCodeFiles())
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, code);
            }
            catch (Exception ex)
            {
                // 受限账户写不了 ProgramData 属正常，用户数据目录那份会兜底
                AppLog.Swallow("announce", "配对码保存 " + path, ex);
            }
        }
    }

    private static string DerivePairCode(string deviceId)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (var c in deviceId)
            {
                h ^= c;
                h *= 16777619;
            }
            return ((int)(h % 1000000)).ToString("D6");
        }
    }

    /// <summary>配对码格式：恰好 6 位十进制数字。</summary>
    public static bool IsValidPairCode(string? code)
    {
        if (code is null || code.Length != 6) return false;
        foreach (var c in code)
        {
            if (c < '0' || c > '9') return false;
        }
        return true;
    }

    // ── 运行状态（喊话页显示用） ──────────────────────────────────────────────

    private static bool _running;
    private static int _failStreak;      // 连续「所有入口都不可达」次数（退避用）
    private static int _backoffSec;      // 当前退避秒数；0 = 正常节奏
    private static CancellationTokenSource? _loopCts;

    /// <summary>轮询是否在跑（false = 开关没开 / 刚被关掉）。</summary>
    public static bool IsRunning { get; private set; }

    /// <summary>最近一次拿到服务器回应的时刻；null = 一次都没连通过。喊话页显示「上次检查」用。</summary>
    public static DateTime? LastPollAt { get; private set; }

    /// <summary>当前退避秒数（&gt;0 = 连续失败退避中）。</summary>
    public static int BackoffSec => _backoffSec;

    // ── 启动 / 停止 ──────────────────────────────────────────────────────────

    /// <summary>启动轮询（App 启动与喊话页打开开关时调）。幂等：已在跑就什么都不做。</summary>
    public static void Start()
    {
        lock (Gate)
        {
            if (!App.Settings.Current.AnnounceEnabled)
            {
                AppLog.Info("announce", "喊话轮询未启动｜原因=设置中未启用定期轮询");
                return;
            }
            if (_running) return;

            _running = true;
            IsRunning = true;
            _failStreak = 0;
            _backoffSec = 0;
            // 每次启动一个独立的取消源，保证 Stop 后旧循环的 Task.Delay 被真正打断；
            // 否则重新开启后会同时存在多条轮询循环。
            _loopCts?.Dispose();
            _loopCts = new CancellationTokenSource();
            var token = _loopCts.Token;
            _ = Task.Run(() => LoopAsync(token));
        }

        AppLog.Begin("announce", $"喊话轮询启动｜间隔={App.Settings.Current.AnnounceIntervalSec}s");
    }

    /// <summary>停止轮询（关掉开关时调）。正在播报的窗口不关，让它自然播完。</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (!_running) return;
            _running = false;
            IsRunning = false;
            try { _loopCts?.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("AnnounceService", "Shared/Net/AnnounceService.cs:149", __ex); }
            _loopCts = null;
        }
        AppLog.Info("announce", "喊话轮询｜结果=已停止");
    }

    /// <summary>改了间隔档之后调一下：未运行则拉起，已运行则下一轮自然生效。</summary>
    public static void RefreshSettings() => Start();

    // ── 轮询主循环 ────────────────────────────────────────────────────────────

    private static async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(NextDelaySec() * 1000, token);
            }
            catch (OperationCanceledException) { return; }

            if (token.IsCancellationRequested) return;

            // 正在播报就跳过这一轮：全屏窗开着，再拉一条只会把它顶掉
            if (AnnounceWindow.IsShowing) continue;

            try
            {
                await PollOnceAsync(token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                AppLog.Fail("announce", ex, "轮询喊话消息");
                lock (Gate) { _failStreak++; _backoffSec = 60; }
            }
        }
    }

    /// <summary>下一轮等待秒数：正常节奏 = 设置档 ±20% 抖动；有退避则用退避值。</summary>
    private static int NextDelaySec()
    {
        if (_backoffSec > 0) return _backoffSec;

        var baseSec = Math.Clamp(App.Settings.Current.AnnounceIntervalSec, 10, 120);
        var jitter = baseSec * 0.2;
        return Math.Max(5, (int)Math.Round(baseSec + (Random.Shared.NextDouble() * 2 - 1) * jitter));
    }

    // ── 入口调用：连接类失败立刻重试一次（自上游 1.8） ─────────────────────────

    /// <summary>
    /// 调一个入口，**连接类失败就当场重试一次**。
    /// <para>
    /// 原因：主入口 <c>api.classsoftwarehub.cn</c> 走国内 CDN，TLS 握手丢包属概率性失败，
    /// 旧逻辑一次失败就换入口，而三个入口只有它能通，整轮会被误判为"服务器不可达"。
    /// 连试两次可将成功率从 1/5 提至约 1/3，代价 150 毫秒。
    /// </para>
    /// <para>
    /// ⚠️ **超时不重试**：重试只会把等待翻倍（单次已 6 秒）。
    /// 只有连接被拒 / TLS 握手失败这类"根本没建立起来"的才重试。
    /// </para>
    /// </summary>
    private static async Task<(HttpResponseMessage? Response, string? Error)> RequestWithRetryAsync(
        Func<Task<HttpResponseMessage>> send, CancellationToken token = default)
    {
        string? last = null;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                return (await send(), null);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;   // 通道被关掉：不是"这个入口不通"，交给调用方作废整轮
            }
            catch (Exception ex)
            {
                last = ex.Message;
                if (attempt == 2 || IsTimeout(ex)) break;
                await Task.Delay(150, token);
            }
        }

        return (null, last);
    }

    /// <summary>是不是"等到超时"（而不是握手失败）。HttpClient 的超时以 TaskCanceledException 抛出。</summary>
    private static bool IsTimeout(Exception ex) =>
        ex is TimeoutException
        || ex.InnerException is TimeoutException
        || ex is TaskCanceledException { InnerException: not null };

    /// <summary>
    /// 把异常信息压成一行短句 —— 完整堆栈对"到底哪条域名不通"毫无帮助，只会把日志撑爆。
    /// 保留 Win32 / 套接字错误的原文（那才是排障要看的东西）。
    /// </summary>
    private static string Shorten(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "未知原因";

        var text = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 90 ? text : text[..90] + "…";
    }

    private static async Task PollOnceAsync(CancellationToken token)
    {
        var name = Uri.EscapeDataString((Environment.MachineName ?? "").Trim());
        var query = $"deviceId={DeviceFingerprint.Value}&pairCode={MyPairCode}&name={name}";
        var gotAnswer = false;   // 只要有一个入口回了 HTTP 状态就算"网络通"
        var tried = 0;           // 这一轮实际试了几个入口（入口清单改了要能一眼看出来）
        var failures = new List<string>();   // 每个入口各自怎么失败的（现场排障要能一眼看出是哪条）

        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            tried++;

            var (resp, error) = await RequestWithRetryAsync(
                () => PollHttp.GetAsync(baseUrl.TrimEnd('/') + "/api/announce/poll?" + query, token), token);

            if (resp is null)
            {
                failures.Add($"{new Uri(baseUrl).Host} {Shorten(error)}");
                continue;   // 这个入口不通，换下一个
            }

            gotAnswer = true;   // 拿到 HTTP 回应就算"网络通"，之后的判断只看状态码

            using (resp)
            {
                // 204 = 没有新喊话（最常见的一态）
                if (resp.StatusCode == System.Net.HttpStatusCode.NoContent)
                {
                    MarkOk(baseUrl);
                    return;
                }

                if (resp.StatusCode == System.Net.HttpStatusCode.OK)
                {
                    var body = await resp.Content.ReadAsStringAsync();
                    var msg = AnnounceMessage.Parse(body);
                    MarkOk(baseUrl);
                    if (msg is null)
                    {
                        AppLog.Warn("announce", $"轮询响应无法解析｜HTTP=200｜响应长度={body.Length}");
                        return;
                    }
                    OnMessage(msg);
                    return;
                }

                if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    // 固定码广播方案下 poll 不应出现 403。真见到就是服务端语义变了 —— Warn 加退避，
                    // 但别把轮询停死（停了之后没人会去重新拉起来）。
                    AppLog.Warn("announce", "轮询被拒绝｜HTTP=403｜原因=服务端不认可本机（接口语义可能已变更）");
                    lock (Gate) { _backoffSec = 60; }
                    return;
                }

                if ((int)resp.StatusCode >= 500)
                {
                    continue;   // 服务端抖了，换下一个入口
                }

                // 其他 4xx：参数是我们自己拼的，重试也不会好，记一笔就回
                AppLog.Warn("announce", $"轮询失败｜HTTP={(int)resp.StatusCode}｜处置=放弃本轮");
                return;
            }
        }

        if (!gotAnswer)
        {
            if (token.IsCancellationRequested) return;

            lock (Gate)
            {
                _failStreak++;
                _backoffSec = Math.Min(120, 15 * (1 << Math.Min(_failStreak, 3)));   // 15/30/60/120 封顶
                if (_failStreak == 1 || _failStreak % 5 == 0)
                    AppLog.Warn("announce",
                        $"轮询失败｜原因=全部入口不可达｜连续失败轮次={_failStreak}"
                        + $"｜已尝试入口={tried}/{ShellConfig.SubmitEndpoints.Length}｜退避={_backoffSec}s"
                        + (failures.Count > 0 ? "｜逐条=" + string.Join("；", failures) : ""));
            }
        }
    }

    private static void MarkOk(string baseUrl)
    {
        lock (Gate)
        {
            _failStreak = 0;
            _backoffSec = 0;
            LastPollAt = DateTime.Now;
        }
        ShellConfig.RememberSubmitEndpoint(baseUrl);   // 与投稿共享入口健康度
    }

    private static readonly Queue<string> _recentIds = new();

    /// <summary>
    /// 统一的展示入口：服务器通道与局域网通道共用。
    /// 两条路可能把同一条消息各送一次（本机既开着接收又在轮询），按 id 去重。
    /// ⛔ 日志只记 id / 长度 / 有无署名，不记正文 —— 教室机日志学生可能翻得到。
    /// </summary>
    public static void DispatchMessage(AnnounceMessage msg, string via)
    {
        lock (Gate)
        {
            if (!string.IsNullOrEmpty(msg.Id))
            {
                if (_recentIds.Contains(msg.Id))
                {
                    AppLog.Info("announce", $"喊话消息重复｜消息={msg.Id}｜来源通道={via}｜处置=忽略");
                    return;
                }
                _recentIds.Enqueue(msg.Id);
                while (_recentIds.Count > 20) _recentIds.Dequeue();
            }
        }

        AppLog.Begin("announce", $"收到喊话｜消息={msg.Id}｜来源通道={via}｜正文长度={msg.Text.Length}"
            + $"｜时长={msg.Duration}s｜署名={(string.IsNullOrEmpty(msg.From) ? "无" : msg.From)}");

        // ⛔ 不要加「UI 调度器是否已抓到」之类的闸门：只开局域网接收、没开服务器轮询的
        //    教室机会因此丢掉全部消息（默认设置正是这样）。两个版本的派发入口都走到
        //    SharedHost.UiPost（桌面 DispatcherQueue / Win7 Dispatcher.UIThread），
        //    由各仓库在启动时装配，共享层不认识任何一个。
        SharedHost.UiPost(() =>
        {
            try
            {
                var s = App.Settings.Current;
                AnnounceWindow.Show(msg, quiet: s.AnnounceQuietMode, speak: s.AnnounceSpeakText);
            }
            catch (Exception ex)
            {
                AppLog.Fail("announce", ex, "显示喊话窗口");
            }
        });
    }

    /// <summary>收到喊话（服务器通道）：转给统一展示入口。</summary>
    private static void OnMessage(AnnounceMessage msg) => DispatchMessage(msg, "服务器");

    // ── 发送（桌面端发送区用；手机场景走网页端） ──────────────────────────────

    /// <summary>SendAsync 结果。Devices = 送达设备数；Failed = 失败的码数；Error = 首个失败码。</summary>
    public sealed record SendResult(bool Ok, string Error, int Devices, int Failed);

    /// <summary>
    /// 发一条喊话（与网页端同一组接口，多入口回退一致）。
    /// <paramref name="targetCodes"/> = 勾选设备的配对码名单，逐码顺序发送 —— 服务端限流按码计，不同码互不影响。
    /// ⛔ 日志只记长度与结果，不记正文。
    /// </summary>
    public static async Task<SendResult> SendAsync(string text, string from, int duration, IReadOnlyList<string>? targetCodes = null)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 || text.Length > 100) return new SendResult(false, "bad_request", 0, 0);

        var codes = targetCodes?.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList() ?? new List<string>();
        if (codes.Count == 0) return new SendResult(false, "no_target", 0, 0);

        AppLog.Begin("announce", $"发送喊话｜正文长度={text.Length}｜时长={duration}s｜目标设备数={codes.Count}"
            + $"｜署名={(string.IsNullOrWhiteSpace(from) ? "无" : from)}");

        var devices = 0;
        var failed = new List<string>();
        foreach (var code in codes)
        {
            var (ok, err, dev) = await SendToOneAsync(code, text, from, duration);
            if (ok) devices += dev;
            else failed.Add(code + (string.IsNullOrEmpty(err) ? "" : $"({err})"));
        }

        if (failed.Count == 0)
        {
            AppLog.Done("announce", $"发送喊话成功｜送达设备数={devices}");
            return new SendResult(true, "", devices, 0);
        }

        AppLog.Warn("announce", $"发送喊话部分失败｜成功={codes.Count - failed.Count}｜失败={failed.Count}"
            + $"｜失败目标={string.Join(", ", failed)}");
        return new SendResult(failed.Count < codes.Count, failed[0], devices, failed.Count);
    }

    private static async Task<(bool Ok, string Error, int Devices)> SendToOneAsync(string code, string text, string from, int duration)
    {
        var payload = JsonSerializer.Serialize(new
        {
            pairCode = code,
            text,
            from = (from ?? "").Trim(),
            duration,
        });

        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            var (resp, _) = await RequestWithRetryAsync(async () =>
            {
                // ⚠️ 每次尝试都要新建 content：StringContent 用完即弃，重试时拿旧的那个会抛 ObjectDisposed
                var content = new StringContent(payload, Encoding.UTF8, "application/json");
                try
                {
                    return await Http.PostAsync(baseUrl.TrimEnd('/') + "/api/announce/send", content);
                }
                finally
                {
                    content.Dispose();
                }
            });

            if (resp is null) continue;   // 这个入口连不上，换下一个

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync();
                if ((int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300)
                {
                    var devices = 0;
                    try
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.TryGetProperty("devices", out var d) && d.TryGetInt32(out var n)) devices = n;
                    }
                    catch { /* 解不出就当 0，不影响成功判定 */ }
                    ShellConfig.RememberSubmitEndpoint(baseUrl);
                    return (true, "", devices);
                }

                var err = "";
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("error", out var e)) err = e.GetString() ?? "";
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("AnnounceService", "Shared/Net/AnnounceService.cs:488", __ex); }

                // 限流 / 无设备这类确定性失败不用换入口重试，直接回
                if (resp.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                    || resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    return (false, string.IsNullOrEmpty(err) ? "rejected" : err, 0);

                if ((int)resp.StatusCode >= 500) continue;   // 服务端抖了，换下一个

                return (false, string.IsNullOrEmpty(err) ? "rejected" : err, 0);
            }
        }

        return (false, "unreachable", 0);
    }

    // ── 服务端登记：谁保存了本机配对码 ────────────────────────────────────────
    // 局域网内由 AnnounceLanService 直连对端解决（已经能用）；不在同一网段时走这里。
    // ⚠️ 服务端目前**还没实现**这三个端点，协议见 docs/教室喊话-服务端接口.md。
    //    404 / 网络不通一律按「服务端暂不支持」降级：不抛错、不打扰用户，
    //    功能退回「只有局域网能管理登记」，等服务端上线后自动生效。

    /// <summary>服务端返回的一条登记。</summary>
    public sealed record ServerBinder(string Id, string Name, string Label, long Ts);

    /// <summary>向服务端登记「本机保存了这台电脑」。false = 服务端未实现或不可达（属正常情况）。</summary>
    public static async Task<bool> BindAsync(string pairCode, string name, string label)
    {
        var payload = JsonSerializer.Serialize(new
        {
            pairCode,
            senderId = DeviceFingerprint.Value,
            name = (name ?? "").Trim(),
            label = (label ?? "").Trim(),
        });

        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            try
            {
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(baseUrl.TrimEnd('/') + "/api/announce/bind", content);

                if ((int)resp.StatusCode is >= 200 and < 300)
                {
                    ShellConfig.RememberSubmitEndpoint(baseUrl);
                    AppLog.Step("announce", "服务端登记完成｜内容=本机保存关系");
                    return true;
                }

                AppLog.Warn("announce", $"服务端登记未成功｜HTTP={(int)resp.StatusCode}｜说明=服务端未实现该接口时属预期");
                return false;
            }
            catch (Exception ex)
            {
                AppLog.Catch("announce", "服务端登记保存关系", ex);
            }
        }

        return false;
    }

    /// <summary>
    /// 拉取「谁保存了本机配对码」的服务端名单。
    /// 返回 null = 服务端不支持或不可达（调用方保持现有本地记录，不做任何清理）。
    /// </summary>
    public static async Task<IReadOnlyList<ServerBinder>?> ListBindersAsync()
    {
        var query = $"pairCode={MyPairCode}&deviceId={DeviceFingerprint.Value}";

        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            try
            {
                using var resp = await Http.GetAsync(baseUrl.TrimEnd('/') + "/api/announce/binders?" + query);
                if (!resp.IsSuccessStatusCode) return null;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                if (!doc.RootElement.TryGetProperty("binders", out var arr)
                    || arr.ValueKind != JsonValueKind.Array)
                    return null;

                var list = new List<ServerBinder>();
                foreach (var e in arr.EnumerateArray())
                {
                    var id = e.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                    if (id.Length == 0) continue;

                    list.Add(new ServerBinder(
                        id,
                        e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                        e.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "",
                        e.TryGetProperty("ts", out var t) && t.TryGetInt64(out var ts) ? ts : 0));
                }

                ShellConfig.RememberSubmitEndpoint(baseUrl);
                return list;
            }
            catch
            {
                // 换下一个入口
            }
        }

        return null;
    }

    /// <summary>
    /// 让服务端移除某台机器对本机码的登记（senderId 为 null = 全部清空）。
    /// 服务端据此把该发送端标记为 revoked，它下次发送会收到 403 revoked 并自行删除本地记录。
    /// </summary>
    public static async Task<bool> UnbindAsync(string? senderId)
    {
        var payload = JsonSerializer.Serialize(new
        {
            pairCode = MyPairCode,
            deviceId = DeviceFingerprint.Value,
            senderId,
        });

        foreach (var baseUrl in ShellConfig.OrderedSubmitEndpoints())
        {
            try
            {
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(baseUrl.TrimEnd('/') + "/api/announce/unbind", content);

                if ((int)resp.StatusCode is >= 200 and < 300)
                {
                    ShellConfig.RememberSubmitEndpoint(baseUrl);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                AppLog.Catch("announce", "服务端解除登记", ex);
            }
        }

        return false;
    }
}
