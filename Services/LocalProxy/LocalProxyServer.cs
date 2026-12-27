using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 环回代理服务（v1.3 开发清单 06–09；2026-12-26 加全局加速的转发代理 + PAC）。
///
/// <para>两种入口共用同一个 127.0.0.1 随机端口：</para>
/// <list type="bullet">
///   <item>软件加速：<c>/{token}/fetch?url=…</c>，只给本进程的 GitHub 出站请求用；</item>
///   <item>全局加速：<c>CONNECT host:443</c>（系统 PAC 只分流 GitHub 白名单主机）+
///         <c>GET /proxy.pac</c>；HTTPS 由本地证书终止后按原地址选路，非 GET / HEAD 直接透传。</item>
/// </list>
/// 用 TcpListener 而不是 HttpListener：后者走 http.sys，不注册 URL ACL 普通用户绑不上。
/// </summary>
public sealed class LocalProxyServer
{
    private const int HeaderTimeoutMs = 8000;
    private const int ReadTimeoutMs = 15000;
    private const int AttemptsPerCandidate = 2;
    private const int MaxRedirects = 5;
    private const int BufferSize = 64 * 1024;
    private const int MaxBodyBytes = 8 * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttp();

    private static readonly HashSet<string> SkipResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailer", "Transfer-Encoding", "Upgrade", "Content-Length",
    };

    private static readonly HashSet<string> SkipRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authorization",
        "TE", "Trailer", "Transfer-Encoding", "Upgrade", "User-Agent",
    };

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub 接口没带 User-Agent 直接 403（原来各调用方自己带了，经反代这一层不能丢）
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ClassSoftwareHub-Desktop");
        return client;
    }

    private readonly LocalProxyBreaker _breaker = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private int _port;

    public bool IsRunning { get; private set; }

    public string Token { get; private set; } = "";

    public int Port => _port;

    public string Address => $"http://127.0.0.1:{_port}/";

    private string HostHeader => $"127.0.0.1:{_port}";

    public bool Start(out string reason)
    {
        Stop();
        reason = "";
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            _listener = listener;
            _port = port;
            Token = NewToken();
            _cts = new CancellationTokenSource();
            IsRunning = true;

            var token = _cts.Token;
            _ = Task.Run(() => LoopAsync(listener, token));
            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private async Task LoopAsync(TcpListener listener, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { break; }
                catch (Exception ex)
                {
                    AppLog.Warn("local-proxy", "监听循环中断：" + ex.Message);
                    break;
                }

                _ = Task.Run(() => HandleClientAsync(client, stop));
            }
        }
        finally
        {
            // 不是 Stop() 取消的（监听意外中断）⇒ 置 IsRunning=false，BuildUrl 随即回落直连
            if (!stop.IsCancellationRequested)
            {
                IsRunning = false;
                AppLog.Warn("local-proxy", "监听循环已退出，本地反代回落直连");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, stop).ConfigureAwait(false);
                if (request is null) return;

                var method = request.Method.ToUpperInvariant();

                // 全局加速：浏览器经系统 PAC 发来的 HTTPS 隧道请求
                if (method == "CONNECT")
                {
                    await HandleConnectAsync(stream, request, stop).ConfigureAwait(false);
                    return;
                }

                // 明文 HTTP 代理请求（http://github.com/…）：GitHub 只走 HTTPS，直接 301 让浏览器改发 CONNECT
                if (request.Target.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    if (Uri.TryCreate(request.Target, UriKind.Absolute, out var plain) && LocalProxyPolicy.IsAllowedHost(plain.Host))
                        await WriteRedirectToHttpsAsync(stream, plain, stop).ConfigureAwait(false);
                    else
                        await WriteSimpleAsync(stream, 403, "Forbidden", stop).ConfigureAwait(false);
                    return;
                }

                var host = request.Header("Host") ?? "";
                if (!string.Equals(host, HostHeader, StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSimpleAsync(stream, 403, "Forbidden", stop).ConfigureAwait(false);
                    return;
                }

                var target = request.Target;
                var queryAt = target.IndexOf('?');
                var path = queryAt >= 0 ? target[..queryAt] : target;
                var query = queryAt >= 0 ? target[(queryAt + 1)..] : "";

                // 系统 PAC 脚本（Windows 拉取自动代理配置时用，NoAuth / NoToken）
                if (string.Equals(path, "/proxy.pac", StringComparison.Ordinal))
                {
                    if (method != "GET" && method != "HEAD")
                    {
                        await WriteSimpleAsync(stream, 405, "Method Not Allowed", stop).ConfigureAwait(false);
                        return;
                    }
                    await WritePacAsync(stream, method, stop).ConfigureAwait(false);
                    return;
                }

                if (method != "GET" && method != "HEAD")
                {
                    await WriteSimpleAsync(stream, 405, "Method Not Allowed", stop).ConfigureAwait(false);
                    return;
                }

                if (!string.Equals(path, "/" + Token + "/" + LocalProxyPolicy.FetchSegment, StringComparison.Ordinal))
                {
                    await WriteSimpleAsync(stream, 404, "Not Found", stop).ConfigureAwait(false);
                    return;
                }

                var origin = QueryValue(query, "url");
                if (string.IsNullOrEmpty(origin) || !LocalProxyPolicy.IsAllowedTarget(origin))
                {
                    await WriteSimpleAsync(stream, 403, "Forbidden", stop).ConfigureAwait(false);
                    return;
                }

                await ForwardAsync(stream, request, origin, stop).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLog.Warn("local-proxy", "处理请求失败：" + ex.Message);
            }
        }
    }

    // ── 全局加速：CONNECT + 本地证书终止 TLS ─────────────────────────────

    private async Task HandleConnectAsync(NetworkStream stream, HttpRequestData request, CancellationToken stop)
    {
        var target = request.Target;
        var colon = target.LastIndexOf(':');
        var host = colon > 0 ? target[..colon] : target;
        var portText = colon > 0 ? target[(colon + 1)..] : "443";

        if (!int.TryParse(portText, out var port) || port != 443 || !LocalProxyPolicy.IsAllowedHost(host))
        {
            await WriteSimpleAsync(stream, 403, "Forbidden", stop).ConfigureAwait(false);
            return;
        }

        var context = LocalProxyCertificateAuthority.GetServerContext(host);
        if (context is null)
        {
            await WriteSimpleAsync(stream, 403, "Forbidden", stop).ConfigureAwait(false);
            return;
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 Connection Established\r\nProxy-Agent: ClassSoftwareHub\r\n\r\n"), stop).ConfigureAwait(false);
        await stream.FlushAsync(stop).ConfigureAwait(false);

        await using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stop);
            handshake.CancelAfter(10000);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificateContext = context,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11 },
            }, handshake.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", $"全局加速 TLS 握手失败（{host}）：{ex.Message}");
            LocalProxyLog.Warn($"全局加速握手失败 · {host} · {ex.Message}");
            return;
        }

        var inner = await ReadRequestAsync(tls, stop).ConfigureAwait(false);
        if (inner is null) return;

        if (!inner.Target.StartsWith('/'))
        {
            await WriteSimpleAsync(tls, 400, "Bad Request", stop).ConfigureAwait(false);
            return;
        }

        var origin = $"https://{host}{inner.Target}";
        if (!LocalProxyPolicy.IsAllowedTarget(origin))
        {
            await WriteSimpleAsync(tls, 403, "Forbidden", stop).ConfigureAwait(false);
            return;
        }

        var method = inner.Method.ToUpperInvariant();
        if (method is "GET" or "HEAD")
        {
            await ForwardAsync(tls, inner, origin, stop).ConfigureAwait(false);
        }
        else
        {
            await ForwardWithBodyAsync(tls, inner, origin, stop).ConfigureAwait(false);
        }
    }

    private async Task WritePacAsync(Stream stream, string method, CancellationToken stop)
    {
        var body = Encoding.UTF8.GetBytes(LocalProxySystemProxy.BuildPac(_port));
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop).ConfigureAwait(false);
        if (method != "HEAD") await stream.WriteAsync(body, stop).ConfigureAwait(false);
        await stream.FlushAsync(stop).ConfigureAwait(false);
    }

    private static async Task WriteRedirectToHttpsAsync(Stream stream, Uri plain, CancellationToken stop)
    {
        var location = "https://" + plain.Authority + plain.PathAndQuery;
        var head = $"HTTP/1.1 301 Moved Permanently\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop).ConfigureAwait(false);
        await stream.FlushAsync(stop).ConfigureAwait(false);
    }

    /// <summary>非 GET / HEAD（表单、接口调用等）：不做镜像改写，按原地址直连并把请求体一起带上。</summary>
    private async Task ForwardWithBodyAsync(Stream clientStream, HttpRequestData request, string origin, CancellationToken stop)
    {
        var resourceClass = LocalProxyPolicy.ResourceClass(origin);
        var method = request.Method.ToUpperInvariant();
        var metrics = LocalProxyMetrics.Current;

        if (request.Header("Transfer-Encoding")?.Contains("chunked", StringComparison.OrdinalIgnoreCase) == true)
        {
            await WriteSimpleAsync(clientStream, 501, "Not Implemented", stop).ConfigureAwait(false);
            return;
        }

        var body = Array.Empty<byte>();
        var lengthHeader = request.Header("Content-Length");
        if (!string.IsNullOrEmpty(lengthHeader))
        {
            if (!long.TryParse(lengthHeader, out var length) || length < 0)
            {
                await WriteSimpleAsync(clientStream, 400, "Bad Request", stop).ConfigureAwait(false);
                return;
            }
            if (length > MaxBodyBytes)
            {
                await WriteSimpleAsync(clientStream, 413, "Payload Too Large", stop).ConfigureAwait(false);
                return;
            }
            if (length > 0)
            {
                body = new byte[length];
                var got = 0;
                if (request.Extra.Length > 0)
                {
                    var take = Math.Min(request.Extra.Length, body.Length);
                    Array.Copy(request.Extra, 0, body, 0, take);
                    got = take;
                }
                while (got < body.Length)
                {
                    var read = await clientStream.ReadAsync(body.AsMemory(got), stop).ConfigureAwait(false);
                    if (read <= 0) break;
                    got += read;
                }
                if (got < body.Length)
                {
                    await WriteSimpleAsync(clientStream, 400, "Bad Request", stop).ConfigureAwait(false);
                    return;
                }
            }
        }

        var candidates = new List<string?> { null };

        var lastError = "";
        foreach (var pinIp in candidates)
        {
            var route = LocalProxyPolicy.HostOf(origin) + (pinIp is null ? "" : "@" + pinIp);
            metrics.Request(resourceClass, route);
            var watch = Stopwatch.StartNew();
            try
            {
                using var message = new HttpRequestMessage(new HttpMethod(method), origin);
                if (body.Length > 0) message.Content = new ByteArrayContent(body);

                foreach (var pair in request.Headers)
                {
                    if (SkipRequestHeaders.Contains(pair.Key)) continue;
                    if (message.Content is not null && pair.Key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
                        message.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
                    else if (!message.Headers.TryAddWithoutValidation(pair.Key, pair.Value))
                        message.Content?.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
                cts.CancelAfter(ReadTimeoutMs);
                using var response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);

                var status = (int)response.StatusCode;
                var bytes = await WriteResponseAsync(clientStream, response, new HttpMethod(method), stop).ConfigureAwait(false);
                if (status < 400)
                {
                    metrics.Success(resourceClass, route, bytes, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds);
                    LocalProxyLog.Info(Describe(resourceClass, route, status, bytes, watch.Elapsed));
                }
                else
                {
                    metrics.Failure(resourceClass, route);
                    LocalProxyLog.Warn(Describe(resourceClass, route, status, bytes, watch.Elapsed));
                }
                return;
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                lastError = "透传超时";
                metrics.Failure(resourceClass, route);
                LocalProxyLog.Warn($"透传超时 · {ClassLabel(resourceClass)} · {route}");
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                metrics.Failure(resourceClass, route);
                LocalProxyLog.Warn($"透传失败 · {ClassLabel(resourceClass)} · {route} · {lastError}");
            }
        }

        if (stop.IsCancellationRequested) return;
        try { await WriteSimpleAsync(clientStream, 502, "Bad Gateway", stop).ConfigureAwait(false); } catch { }
    }

    // ── 软件加速 / 全局加速共用的选路转发 ────────────────────────────────

    private static string QueryValue(string query, string name)
    {
        foreach (var pair in query.Split('&'))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            if (!string.Equals(pair[..eq], name, StringComparison.OrdinalIgnoreCase)) continue;
            var raw = pair[(eq + 1)..].Replace('+', ' ');
            try { return Uri.UnescapeDataString(raw); }
            catch { return raw; }
        }
        return "";
    }

    private async Task ForwardAsync(Stream clientStream, HttpRequestData request, string origin, CancellationToken stop)
    {
        var resourceClass = LocalProxyPolicy.ResourceClass(origin);
        var metrics = LocalProxyMetrics.Current;
        var method = new HttpMethod(request.Method.ToUpperInvariant());

        var candidates = await ResolveCandidatesAsync(origin, resourceClass, stop).ConfigureAwait(false);

        var lastError = "";
        var triedDirect = false;

        foreach (var candidate in candidates)
        {
            if (candidate.PinIp is null && string.Equals(candidate.Url, origin, StringComparison.Ordinal)) triedDirect = true;

            var route = LocalProxyPolicy.HostOf(candidate.Url);
            if (!string.IsNullOrEmpty(candidate.PinIp)) route += "@" + candidate.PinIp;
            if (!_breaker.TryEnter(route))
            {
                continue;   // 熔断打开：跳过这条线路（熔断计数只记实际触发，不把跳过也记成熔断）
            }

            metrics.Request(resourceClass, route);

            var attempts = candidate.PinIp is not null ? 1 : AttemptsPerCandidate;
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0)
                {
                    metrics.Retry(resourceClass, route);
                    try { await Task.Delay(BackoffMs(attempt), stop).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }

                var watch = Stopwatch.StartNew();
                var outcome = await AttemptAsync(method, candidate, request, stop).ConfigureAwait(false);
                if (outcome.Aborted) return;

                if (outcome.Response is { } response)
                {
                    var ttfbMs = watch.Elapsed.TotalMilliseconds;
                    var status = (int)response.StatusCode;
                    var bytes = await WriteResponseAsync(clientStream, response, method, stop).ConfigureAwait(false);
                    response.Dispose();

                    if (status < 400)
                    {
                        _breaker.Success(route);
                        metrics.Success(resourceClass, route, bytes, ttfbMs, watch.Elapsed.TotalMilliseconds);
                        LocalProxyLog.Info(Describe(resourceClass, route, status, bytes, watch.Elapsed));
                    }
                    else
                    {
                        metrics.Failure(resourceClass, route);
                        LocalProxyLog.Warn(Describe(resourceClass, route, status, bytes, watch.Elapsed));
                    }
                    return;
                }

                lastError = outcome.Error ?? "失败";
                metrics.Failure(resourceClass, route);
                LocalProxyLog.Warn($"线路不可用 · {route} · {ClassLabel(resourceClass)} · {lastError}");
                if (_breaker.Failure(route)) metrics.BreakerTrip(resourceClass, route);
            }

            AppLog.Warn("local-proxy", $"线路 {route} 不通｜{resourceClass}｜{lastError}");
        }

        if (!triedDirect)
        {
            metrics.DirectFallback(resourceClass, "direct");
            var watch = Stopwatch.StartNew();
            var direct = await AttemptAsync(method, DownloadCandidate.Direct(origin), request, stop).ConfigureAwait(false);
            if (direct.Aborted) return;

            if (direct.Response is { } directResponse)
            {
                var status = (int)directResponse.StatusCode;
                var bytes = await WriteResponseAsync(clientStream, directResponse, method, stop).ConfigureAwait(false);
                directResponse.Dispose();
                if (status < 400)
                {
                    metrics.Success(resourceClass, "direct", bytes, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds);
                    LocalProxyLog.Info(Describe(resourceClass, "direct", status, bytes, watch.Elapsed));
                }
                else
                {
                    metrics.Failure(resourceClass, "direct");
                    LocalProxyLog.Warn(Describe(resourceClass, "direct", status, bytes, watch.Elapsed));
                }
                return;
            }

            lastError = direct.Error ?? lastError;
        }

        AppLog.Warn("local-proxy", $"全部线路失败｜{resourceClass}｜{lastError}");
        LocalProxyLog.Error($"全部线路失败 · {ClassLabel(resourceClass)} · {lastError}");
        await WriteSimpleAsync(clientStream, 502, "Bad Gateway", stop).ConfigureAwait(false);
    }

    private static string Describe(string resourceClass, string route, int status, long bytes, TimeSpan elapsed)
        => $"{ClassLabel(resourceClass)} · {route} · HTTP {status} · {LocalProxyLog.FormatBytes(bytes)} · {elapsed.TotalMilliseconds:0} ms";

    private static string ClassLabel(string resourceClass) => resourceClass switch
    {
        "raw" => "源码文件",
        "api" => "接口",
        "codeload" => "压缩包",
        "objects" => "发布文件",
        "release" => "发布下载",
        "archive" => "仓库归档",
        "assets" => "页面资源",
        "web" => "网页",
        _ => "其他",
    };

    private async Task<IReadOnlyList<DownloadCandidate>> ResolveCandidatesAsync(string origin, string resourceClass, CancellationToken stop)
    {
        try
        {
            var candidates = await GithubRoute.ResolveAsync(origin, stop).ConfigureAwait(false);
            if (candidates.Count > 0) return candidates;
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", $"选路失败，回落直连｜{resourceClass}｜{ex.Message}");
            LocalProxyMetrics.Current.DirectFallback(resourceClass, "direct");
        }

        return new[] { DownloadCandidate.Direct(origin) };
    }

    private async Task<AttemptOutcome> AttemptAsync(HttpMethod method, DownloadCandidate candidate, HttpRequestData clientRequest, CancellationToken stop)
    {
        Uri current;
        try { current = new Uri(candidate.Url); }
        catch (Exception ex) { return AttemptOutcome.Fail("地址无效：" + ex.Message); }

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!LocalProxyPolicy.IsAllowedHop(current)) return AttemptOutcome.Fail("重定向目标不在白名单");

            using var request = new HttpRequestMessage(method, current);
            clientRequest.CopyTo(request);
            if (LocalProxyPolicy.IsAllowedHost(current.Host)) clientRequest.CopyCookieTo(request);
            candidate.ApplyTo(request);
            AcceleratorAuth.Apply(request);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
            cts.CancelAfter(HeaderTimeoutMs);

            HttpResponseMessage response;
            try
            {
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                return AttemptOutcome.Fail("首包超时");
            }
            catch (OperationCanceledException)
            {
                return AttemptOutcome.AbortedResult;
            }
            catch (Exception ex)
            {
                return AttemptOutcome.Fail(ex.Message);
            }

            var code = (int)response.StatusCode;

            if (code is >= 300 and < 400)
            {
                // 网页请求把 3xx 原样交给浏览器（登录跳转 / 跨域跳转必须由浏览器自己处理）。
                if (!candidate.FollowRedirects) return AttemptOutcome.Ok(response);

                if (response.Headers.Location is { } location)
                {
                    Uri next;
                    try { next = location.IsAbsoluteUri ? location : new Uri(current, location); }
                    catch
                    {
                        response.Dispose();
                        return AttemptOutcome.Fail("重定向地址无效");
                    }

                    response.Dispose();
                    current = next;
                    continue;
                }
            }

            if (code >= 500)
            {
                response.Dispose();
                return AttemptOutcome.Fail("HTTP " + code);
            }

            return AttemptOutcome.Ok(response);
        }

        return AttemptOutcome.Fail("重定向次数过多");
    }

    private static async Task<long> WriteResponseAsync(Stream output, HttpResponseMessage response, HttpMethod method, CancellationToken stop)
    {
        long written = 0;

        try
        {
            var status = (int)response.StatusCode;
            var length = response.Content.Headers.ContentLength;
            var noBody = method == HttpMethod.Head || status is 204 or 304;
            var chunked = length is not >= 0 && !noBody;

            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(response.ReasonPhrase ?? "OK").Append("\r\n");

            if (length is >= 0) head.Append("Content-Length: ").Append(length.Value).Append("\r\n");
            else if (!noBody) head.Append("Transfer-Encoding: chunked\r\n");

            AppendAllHeaders(head, response);

            head.Append("Connection: close\r\n\r\n");
            await output.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), stop).ConfigureAwait(false);

            if (!noBody)
            {
                await using var body = await response.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
                var buffer = new byte[BufferSize];
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var complete = false;

                while (true)
                {
                    readCts.CancelAfter(ReadTimeoutMs);
                    int read;
                    try { read = await body.ReadAsync(buffer, readCts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }   // 读流超时/取消：按截断处理，不补终止块

                    if (read <= 0) { complete = true; break; }
                    written += read;

                    if (chunked)
                    {
                        var sizeLine = Encoding.ASCII.GetBytes(read.ToString("x") + "\r\n");
                        await output.WriteAsync(sizeLine, stop).ConfigureAwait(false);
                        await output.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
                        await output.WriteAsync(Encoding.ASCII.GetBytes("\r\n"), stop).ConfigureAwait(false);
                    }
                    else
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
                    }
                }

                // 只有读到正常 EOF 才写 chunked 终止块；超时/断流截断时直接断连，让客户端按网络错误重试或换线
                if (chunked && complete) await output.WriteAsync(Encoding.ASCII.GetBytes("0\r\n\r\n"), stop).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", "转发响应中断：" + ex.Message);
        }
        finally
        {
            try { await output.FlushAsync(stop).ConfigureAwait(false); } catch { }
        }

        return written;
    }

    private static void AppendAllHeaders(StringBuilder head, HttpResponseMessage response)
    {
        foreach (var header in response.Headers)
        {
            if (SkipResponseHeaders.Contains(header.Key)) continue;
            AppendValues(head, header.Key, header.Value);
        }
        foreach (var header in response.Content.Headers)
        {
            if (SkipResponseHeaders.Contains(header.Key)) continue;
            AppendValues(head, header.Key, header.Value);
        }
    }

    private static void AppendValues(StringBuilder head, string name, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            if (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0) continue;
            head.Append(name).Append(": ").Append(value).Append("\r\n");
        }
    }

    private static async Task WriteSimpleAsync(Stream stream, int status, string reason, CancellationToken stop)
    {
        var body = Encoding.UTF8.GetBytes(reason);
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop).ConfigureAwait(false);
        await stream.WriteAsync(body, stop).ConfigureAwait(false);
    }

    private static async Task<HttpRequestData?> ReadRequestAsync(Stream stream, CancellationToken stop)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        cts.CancelAfter(HeaderTimeoutMs);

        var buffer = new byte[8192];
        using var collected = new MemoryStream();

        while (collected.Length < 32 * 1024)
        {
            int read;
            try { read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
            catch (IOException) { return null; }

            if (read <= 0) return null;
            collected.Write(buffer, 0, read);

            var text = Encoding.Latin1.GetString(collected.GetBuffer(), 0, (int)collected.Length);
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                var data = ParseRequestHead(text[..end]);
                if (data is null) return null;

                var bodyStart = end + 4;
                var total = (int)collected.Length;
                if (bodyStart < total)
                {
                    data.Extra = new byte[total - bodyStart];
                    Array.Copy(collected.GetBuffer(), bodyStart, data.Extra, 0, data.Extra.Length);
                }
                return data;
            }
        }

        return null;
    }

    private static HttpRequestData? ParseRequestHead(string head)
    {
        var lines = head.Split("\r\n");
        if (lines.Length == 0) return null;

        var parts = lines[0].Split(' ');
        if (parts.Length < 3) return null;

        var data = new HttpRequestData { Method = parts[0], Target = parts[1] };

        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            data.Headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        return data;
    }

    private static int BackoffMs(int attempt) => attempt switch
    {
        1 => 300 + Random.Shared.Next(0, 120),
        _ => 900 + Random.Shared.Next(0, 300),
    };

    private sealed class HttpRequestData
    {
        public string Method { get; init; } = "";
        public string Target { get; init; } = "";
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>请求头之后同一批读到的多余字节（POST 请求体开头）。</summary>
        public byte[] Extra { get; set; } = Array.Empty<byte>();

        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public void CopyCookieTo(HttpRequestMessage request)
        {
            var cookie = Header("Cookie");
            if (cookie is { Length: > 0 }) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        public void CopyTo(HttpRequestMessage request)
        {
            var range = Header("Range");
            if (range is { Length: > 0 } && RangeHeaderValue.TryParse(range, out var parsed)) request.Headers.Range = parsed;

            Copy(request, "If-None-Match");
            Copy(request, "If-Modified-Since");
            Copy(request, "If-Range");
            Copy(request, "Accept");
            Copy(request, "Accept-Language");
            Copy(request, "User-Agent");
            Copy(request, "Referer");
            Copy(request, "Origin");
            Copy(request, "Cache-Control");
            Copy(request, "Pragma");
            Copy(request, "X-Requested-With");
            Copy(request, "X-CSRF-Token");
            Copy(request, "X-GitHub-Target");
            Copy(request, "Sec-Fetch-Dest");
            Copy(request, "Sec-Fetch-Mode");
            Copy(request, "Sec-Fetch-Site");
            Copy(request, "Priority");

            // GitHub 接口的令牌与 API 版本头只给 api.github.com；跟随重定向到别的主机就不带
            if (string.Equals(request.RequestUri?.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                Copy(request, "Authorization");
                Copy(request, "X-GitHub-Api-Version");
            }
        }

        private void Copy(HttpRequestMessage request, string name)
        {
            var value = Header(name);
            if (value is { Length: > 0 }) request.Headers.TryAddWithoutValidation(name, value);
        }
    }

    private readonly struct AttemptOutcome
    {
        public HttpResponseMessage? Response { get; init; }
        public string? Error { get; init; }
        public bool Aborted { get; init; }

        public static AttemptOutcome Ok(HttpResponseMessage response) => new() { Response = response };
        public static AttemptOutcome Fail(string error) => new() { Error = error };
        public static AttemptOutcome AbortedResult => new() { Aborted = true };
    }
}
