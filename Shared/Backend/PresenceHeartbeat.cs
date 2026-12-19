using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Shared.Backend;

/// <summary>
/// 在线心跳：周期性向自建后端报告本机仍在使用，供管理后台统计在线设备。
///
/// <para>
/// 只做一件事：每隔 <see cref="IntervalSec"/> 秒打一次 <c>GET /api/ping</c>，不带任何业务参数。
/// 不要拿教室喊话的消息轮询代替它 —— 喊话出厂默认关闭，关闭时服务端完全看不到这台机器，
/// 而在线统计要回答的是"装了客户端的机器有几台在用"，与是否参加喊话无关。
/// </para>
///
/// <para>
/// ⚠️ 心跳刻意**不挂授权闸门**：请求不带构建标识、设备码、激活凭证。
/// 否则服务端偶发 401/403 时会在用户毫无操作的情况下弹出模态"激活正版"。
/// 服务端在请求入口统一登记在线，不区分是否激活。
/// </para>
///
/// <para>
/// 失败静默：这是后台运营数据，界面不报错。连续失败按 2 的幂退避，上限
/// <see cref="MaxBackoffSec"/> 秒；一旦成功立刻回到正常节奏。
/// </para>
///
/// <para>
/// 线程模型：整个进程一份循环。<see cref="Start"/> 幂等，重复调用不会产生第二条循环；
/// <see cref="Stop"/> 通过取消令牌打断等待，避免残留。
/// </para>
/// </summary>
public static class PresenceHeartbeat
{
    /// <summary>正常间隔。服务端在线窗口为 300 秒，允许连续丢四次。</summary>
    private const int IntervalSec = 60;

    /// <summary>连续失败时的最长等待，避免把不可达的入口一直重打。</summary>
    private const int MaxBackoffSec = 300;

    /// <summary>单次请求超时。后台行为，慢一点无妨，但不能把线程拖住。</summary>
    private const int TimeoutSec = 10;

    private static readonly object Gate = new();
    private static HttpClient? _http;
    private static CancellationTokenSource? _loopCts;
    private static bool _running;

    /// <summary>启动心跳。已启动时直接返回。</summary>
    public static void Start()
    {
        lock (Gate)
        {
            if (_running) return;
            _running = true;

            // 首次启动时建客户端：处理器来自宿主，两边 TLS 策略不同
            _http ??= new HttpClient(SharedHost.Current.CreateHandler())
            {
                Timeout = TimeSpan.FromSeconds(TimeoutSec),
            };

            _loopCts?.Dispose();
            _loopCts = new CancellationTokenSource();
            var token = _loopCts.Token;
            _ = Task.Run(() => LoopAsync(token));
        }

        SafeLog("presence", $"在线心跳启动｜间隔={IntervalSec}s");
    }

    /// <summary>停止心跳（退出前调；不调也会随后台任务一起结束）。</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (!_running) return;
            _running = false;
            try { _loopCts?.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("PresenceHeartbeat", "Shared/Backend/PresenceHeartbeat.cs:79", __ex); }
            _loopCts?.Dispose();
            _loopCts = null;
        }

        SafeLog("presence", "在线心跳已停止");
    }

    private static async Task LoopAsync(CancellationToken token)
    {
        var failures = 0;

        while (!token.IsCancellationRequested)
        {
            if (await PingOnceAsync(token).ConfigureAwait(false))
            {
                failures = 0;
            }
            else
            {
                failures = Math.Min(failures + 1, 4);
            }

            var waitSec = failures == 0
                ? IntervalSec
                : Math.Min(MaxBackoffSec, IntervalSec * (1 << failures));

            try
            {
                await Task.Delay(waitSec * 1000, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 依次尝试各入口，任意一个回 2xx 即算上报成功。
    /// 回 4xx 说明入口通、只是请求被拒（配额或来源判定），换入口没有意义，结束本轮。
    /// </summary>
    private static async Task<bool> PingOnceAsync(CancellationToken token)
    {
        var http = _http;
        if (http is null) return false;

        foreach (var baseUrl in SharedHost.Current.Endpoints())
        {
            if (token.IsCancellationRequested) return false;
            if (string.IsNullOrWhiteSpace(baseUrl)) continue;

            try
            {
                using var resp = await http
                    .GetAsync(baseUrl.TrimEnd('/') + "/api/ping", token)
                    .ConfigureAwait(false);

                if (resp.IsSuccessStatusCode) return true;

                if ((int)resp.StatusCode is >= 400 and < 500)
                {
                    SafeLog("presence", $"在线心跳被拒｜入口={SafeHost(baseUrl)}｜HTTP={(int)resp.StatusCode}");
                    return false;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                // 单个入口不通很常见（三条入口线路不同），换下一个即可，不刷日志噪音
                SafeLog("presence", $"在线心跳失败｜入口={SafeHost(baseUrl)}｜{ex.GetType().Name}");
            }
        }

        return false;
    }

    private static string SafeHost(string baseUrl)
    {
        try { return new Uri(baseUrl).Host; }
        catch { return baseUrl; }
    }

    private static void SafeLog(string module, string message)
    {
        try { SharedHost.Current.Info(module, message); } catch (System.Exception __ex) { global::ClassSoftwareHub.Shared.SharedHost.Swallow("PresenceHeartbeat", "Shared/Backend/PresenceHeartbeat.cs:167", __ex); }
    }
}
