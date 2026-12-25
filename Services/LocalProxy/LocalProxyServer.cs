using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 环回代理服务（v1.3 开发清单 06–09）。只给本进程自己的 GitHub 出站请求用：
/// 绑 127.0.0.1 随机端口 + 进程内随机令牌；只接 GET/HEAD；只代白名单里的 GitHub 地址。
/// 用 TcpListener 而不是 HttpListener：后者走 http.sys，不注册 URL ACL 普通用户绑不上。
/// </summary>
public sealed class LocalProxyServer
{
    private const int HeaderTimeoutMs = 8000;
    private const int ReadTimeoutMs = 15000;
    private const int AttemptsPerCandidate = 2;
    private const int MaxRedirects = 5;
    private const int BufferSize = 64 * 1024;

    private static readonly HttpClient Http = CreateHttp();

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
                if (method != "GET" && method != "HEAD")
                {
                    await WriteSimpleAsync(stream, 405, "Method Not Allowed", stop).ConfigureAwait(false);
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
            if (string.Equals(candidate.Url, origin, StringComparison.Ordinal)) triedDirect = true;

            var route = LocalProxyPolicy.HostOf(candidate.Url);
            if (!_breaker.TryEnter(route))
            {
                continue;   // 熔断打开：跳过这条线路（熔断计数只记实际触发，不把跳过也记成熔断）
            }

            metrics.Request(resourceClass, route);

            for (var attempt = 0; attempt < AttemptsPerCandidate; attempt++)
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
                    }
                    else
                    {
                        metrics.Failure(resourceClass, route);
                    }
                    return;
                }

                lastError = outcome.Error ?? "失败";
                metrics.Failure(resourceClass, route);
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
                if (status < 400) metrics.Success(resourceClass, "direct", bytes, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds);
                else metrics.Failure(resourceClass, "direct");
                return;
            }

            lastError = direct.Error ?? lastError;
        }

        AppLog.Warn("local-proxy", $"全部线路失败｜{resourceClass}｜{lastError}");
        await WriteSimpleAsync(clientStream, 502, "Bad Gateway", stop).ConfigureAwait(false);
    }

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

            if (code is >= 300 and < 400 && response.Headers.Location is { } location)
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
            var length = response.Content.Headers.ContentLength;
            var chunked = length is not >= 0;

            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append((int)response.StatusCode).Append(' ').Append(response.ReasonPhrase ?? "OK").Append("\r\n");

            if (length is >= 0) head.Append("Content-Length: ").Append(length.Value).Append("\r\n");
            else if (method != HttpMethod.Head) head.Append("Transfer-Encoding: chunked\r\n");

            AppendHeader(head, response, "Content-Type");
            AppendHeader(head, response, "Accept-Ranges");
            AppendHeader(head, response, "ETag");
            AppendHeader(head, response, "Last-Modified");
            AppendHeader(head, response, "Content-Disposition");
            AppendHeader(head, response, "Content-Encoding");
            AppendHeader(head, response, "Cache-Control");
            AppendHeader(head, response, "Content-Range");
            AppendHeader(head, response, "X-RateLimit-Limit");
            AppendHeader(head, response, "X-RateLimit-Remaining");
            AppendHeader(head, response, "X-RateLimit-Reset");

            head.Append("Connection: close\r\n\r\n");
            await output.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), stop).ConfigureAwait(false);

            if (method != HttpMethod.Head)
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

    private static void AppendHeader(StringBuilder head, HttpResponseMessage response, string name)
    {
        IEnumerable<string>? values = null;
        if (response.Headers.TryGetValues(name, out var headValues)) values = headValues;
        else if (response.Content.Headers.TryGetValues(name, out var contentValues)) values = contentValues;
        if (values is null) return;

        foreach (var value in values)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] is '\r' or '\n') return;
            }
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

    private static async Task<HttpRequestData?> ReadRequestAsync(NetworkStream stream, CancellationToken stop)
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
            if (end >= 0) return ParseRequestHead(text[..end]);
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

        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public void CopyTo(HttpRequestMessage request)
        {
            var range = Header("Range");
            if (range is { Length: > 0 } && RangeHeaderValue.TryParse(range, out var parsed)) request.Headers.Range = parsed;

            Copy(request, "If-None-Match");
            Copy(request, "If-Modified-Since");
            Copy(request, "If-Range");
            Copy(request, "Accept");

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