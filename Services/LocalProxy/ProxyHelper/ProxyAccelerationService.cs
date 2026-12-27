using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 全局加速本机反向代理（2026-12-26 移植自图吧工具箱 TubaTools SteamAccelerationService，GPL-3.0；
/// 设计源自 Watt Toolkit / FastGithub：独立 DNS、直连 TLS、按域名签叶证书、YARP 流式转发）。
///
/// <para>由提升权限的辅助进程运行：写 hosts 把 GitHub 域名指到 127.0.0.1、监听 80/443、按规则转发上游，
/// 停止或退出时还原 hosts。主程序普通权限，只通过命名管道控制它。</para>
/// </summary>
internal static class ProxyAccelerationService
{
    private const string Begin = "# ClassSoftwareHub Proxy Acceleration BEGIN";
    private const string End = "# ClassSoftwareHub Proxy Acceleration END";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object RecoveryGate = new();

    private static WebApplication? _app;
    private static readonly Dictionary<ProxyRule, HttpMessageInvoker> Clients = new();
    private static readonly Dictionary<string, ProxyRule> Fallbacks = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _domains = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<ProxyRule> _routes = Array.Empty<ProxyRule>();

    private static X509Certificate2? _root;
    private static readonly ConcurrentDictionary<string, X509Certificate2> Leaves = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, (DateTime Expiry, IPAddress[] Addresses)> DnsCache = new(StringComparer.OrdinalIgnoreCase);

    public static bool Running => _app != null;
    public static string Status { get; private set; } = "全局加速未开启";
    public static string LastFailure { get; private set; } = "";

    // 仅本地调试用：临时端口 / 临时 hosts，正常运行时这些环境变量都不存在。
    private static readonly bool TestMode = Environment.GetEnvironmentVariable("CSH_PROXY_TEST_HOSTS") is { Length: > 0 };
    private static int HttpPort => int.TryParse(Environment.GetEnvironmentVariable("CSH_PROXY_TEST_HTTP"), out var p) ? p : 80;
    private static int HttpsPort => int.TryParse(Environment.GetEnvironmentVariable("CSH_PROXY_TEST_HTTPS"), out var p) ? p : 443;

    private static string DataDir => Environment.GetEnvironmentVariable("CSH_PROXY_TEST_DIR") is { Length: > 0 } testDir && TestMode
        ? testDir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassSoftwareHub", "ProxyHelper");

    private static string Journal => Path.Combine(DataDir, "active.json");

    private static string HostsPath => TestMode
        ? Environment.GetEnvironmentVariable("CSH_PROXY_TEST_HOSTS")!
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public static async Task StartAsync(IReadOnlyList<ProxyRule> selected)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Running) return;

            var routes = selected.Where(r => r.Available && r.Domains.Length > 0).ToList();
            if (routes.Count == 0) throw new ArgumentException("没有可用的 GitHub 加速规则。");

            RecoverOnStartup();
            Directory.CreateDirectory(DataDir);

            _routes = routes;
            _domains = routes.SelectMany(r => r.Domains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Fallbacks.Clear();
            foreach (var domain in _domains)
                Fallbacks[domain] = new ProxyRule { Domains = new[] { domain }, Name = "fallback:" + domain };
            LastFailure = "";

            _root = ProxyCertificateStore.EnsureRoot(DataDir, trust: !TestMode);
            File.WriteAllText(Journal, "{\"Version\":2}");

            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                Args = Array.Empty<string>(),
                ContentRootPath = AppContext.BaseDirectory,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(server =>
            {
                server.AddServerHeader = false;
                server.Limits.MaxRequestBodySize = 1024L * 1024 * 1024;
                server.Listen(IPAddress.Loopback, HttpPort, listen => listen.Protocols = HttpProtocols.Http1);
                server.Listen(IPAddress.Loopback, HttpsPort, listen =>
                {
                    listen.Protocols = HttpProtocols.Http1AndHttp2;
                    listen.UseHttps(https => https.ServerCertificateSelector = (_, host) =>
                        host != null && _domains.Contains(host) ? GetLeaf(host) : null);
                });
            });
            builder.Services.AddHttpForwarder();
            var app = builder.Build();

            foreach (var rule in _routes.Concat(Fallbacks.Values))
            {
                Clients[rule] = new HttpMessageInvoker(new TlsTransport(new SocketsHttpHandler
                {
                    UseProxy = false,
                    UseCookies = false,
                    AllowAutoRedirect = false,
                    AutomaticDecompression = DecompressionMethods.None,
                    ConnectTimeout = TimeSpan.FromSeconds(30),
                    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                    ConnectCallback = (context, ct) => ConnectUpstreamAsync(context, rule, ct),
                }));
            }

            var forwarder = app.Services.GetRequiredService<IHttpForwarder>();
            app.Run(async context =>
            {
                var host = context.Request.Host.Host;
                if (!_domains.Contains(host))
                {
                    context.Response.StatusCode = 421;
                    return;
                }

                if (!context.Request.IsHttps)
                {
                    context.Response.Redirect("https://" + host + context.Request.PathBase + context.Request.Path + context.Request.QueryString);
                    return;
                }

                var route = ProxyRuleRouting.Select(_routes, host, context.Request.Path.Value ?? "/") ?? Fallbacks[host];
                if (route.ProxyType is 2 or 3)
                {
                    context.Response.StatusCode = route.ProxyType == 2 ? 200 : 403;
                    return;
                }

                if (route.ProxyType == 1 && Uri.TryCreate("https://" + route.Forward.Split(';')[0], UriKind.Absolute, out var redirect))
                {
                    context.Response.Redirect(redirect.GetLeftPart(UriPartial.Authority) + context.Request.PathBase + context.Request.Path + context.Request.QueryString);
                    return;
                }

                var error = await forwarder.SendAsync(
                    context,
                    "https://" + host + "/",
                    Clients[route],
                    new ForwarderRequestConfig
                    {
                        ActivityTimeout = TimeSpan.FromMinutes(2),
                        Version = HttpVersion.Version11,
                        VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                    },
                    new ProxyRequestTransformer(route));

                if (!context.RequestAborted.IsCancellationRequested && (error != ForwarderError.None || context.Response.StatusCode >= 400))
                {
                    var cause = context.Features.Get<IForwarderErrorFeature>()?.Exception?.GetBaseException();
                    var reason = cause switch
                    {
                        System.Security.Authentication.AuthenticationException => "TLS 证书验证失败",
                        SocketException => "上游连接失败",
                        OperationCanceledException => "上游连接超时",
                        _ => "上游转发失败",
                    };
                    LastFailure = $"{host} · HTTP {context.Response.StatusCode}" + (error == ForwarderError.None ? " · 网站返回错误" : $" · {reason}");
                }
            });

            try
            {
                await app.StartAsync().ConfigureAwait(false);
                WriteHosts(_domains);
                _app = app;
                Status = $"全局加速运行中 · {_domains.Count} 个 GitHub 域名 · 本机 80/443 反向代理";
            }
            catch
            {
                await app.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            DisposeClients();
            RecoverOnStartup();
            DisposeCertificates();
            throw;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task StopAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            RecoverOnStartup();
            var app = _app;
            _app = null;
            if (app != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await app.StopAsync(timeout.Token).ConfigureAwait(false); }
                finally { await app.DisposeAsync().ConfigureAwait(false); }
            }
            DisposeClients();
            DisposeCertificates();
            DnsCache.Clear();
            Status = "全局加速已停止，hosts 已还原";
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>启动或恢复时清掉上次异常退出留下的 hosts 区块。</summary>
    public static void RecoverOnStartup()
    {
        lock (RecoveryGate)
        {
            try
            {
                if (!File.Exists(Journal)) return;
                if (File.Exists(HostsPath))
                {
                    var bytes = File.ReadAllBytes(HostsPath);
                    var clean = RemoveOwnedBlock(bytes);
                    if (!bytes.AsSpan().SequenceEqual(clean)) File.WriteAllBytes(HostsPath, clean);
                }
                File.Delete(Journal);
                FlushDns();
            }
            catch
            {
                // 恢复失败不拦住后续启动
            }
        }
    }

    internal static byte[] RemoveOwnedBlock(byte[] input)
    {
        var start = input.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Begin));
        if (start < 0) return input;
        var tail = input.AsSpan(start).IndexOf(Encoding.ASCII.GetBytes(End));
        if (tail < 0) throw new IOException("加速器 hosts 标记不完整，请先修复 hosts 后重试。");
        var end = start + tail + End.Length;
        if (end < input.Length && input[end] == '\r') end++;
        if (end < input.Length && input[end] == '\n') end++;
        return input.AsSpan(0, start).ToArray().Concat(input.AsSpan(end).ToArray()).ToArray();
    }

    private static void WriteHosts(IEnumerable<string> domains)
    {
        var original = RemoveOwnedBlock(File.ReadAllBytes(HostsPath));
        var append = Encoding.ASCII.GetBytes(
            "\r\n" + Begin + "\r\n"
            + string.Join("\r\n", domains.Select(d => "127.0.0.1 " + d))
            + "\r\n" + End + "\r\n");
        File.WriteAllBytes(HostsPath, original.Concat(append).ToArray());
        FlushDns();
    }

    [DllImport("dnsapi.dll")]
    private static extern bool DnsFlushResolverCache();

    private static void FlushDns()
    {
        try { DnsFlushResolverCache(); } catch { }
    }

    private static X509Certificate2 GetLeaf(string host) => Leaves.GetOrAdd(host, domain =>
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=" + domain, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(domain);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var eku = new OidCollection { new("1.3.6.1.5.5.7.3.1") };
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, false));
        using var cert = req.Create(_root!, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(7), RandomNumberGenerator.GetBytes(16));
        using var withKey = cert.CopyWithPrivateKey(rsa);
        // Schannel 需要已导入密钥句柄的动态服务器证书。
        return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.DefaultKeySet);
    });

    private static void DisposeCertificates()
    {
        foreach (var cert in Leaves.Values) cert.Dispose();
        Leaves.Clear();
        _root?.Dispose();
        _root = null;
    }

    private static void DisposeClients()
    {
        foreach (var client in Clients.Values) client.Dispose();
        Clients.Clear();
    }

    private static async ValueTask<Stream> ConnectUpstreamAsync(
        SocketsHttpConnectionContext context, ProxyRule route, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        Exception? lastError = null;

        // 规则里写的转发目标（IP 或域名）优先；全部失败或没有转发目标时再解析原域名本身。
        foreach (var destination in route.Forward
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .Where(d => Uri.CheckHostName(d) != UriHostNameType.Unknown)
                     .Append(host)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IPAddress[] ips;
            try
            {
                ips = IPAddress.TryParse(destination, out var direct) ? new[] { direct } : await ResolveAsync(destination, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or SocketException)
            {
                lastError = ex;
                continue;
            }

            foreach (var ip in ips.Where(IsPublicAddress))
            foreach (var sni in new[]
                     {
                         destination == host ? host : route.Sni == "@domain" ? host : route.Sni,
                         ip.ToString(), destination, host,
                     }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal))
            {
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(6));
                    await socket.ConnectAsync(ip, 443, timeout.Token).ConfigureAwait(false);
                    var ssl = new SslStream(new NetworkStream(socket, true), false, (_, certificate, _, errors) =>
                        certificate is X509Certificate2 cert && IsValidUpstreamCertificate(cert, errors, host, destination, sni!));
                    try
                    {
                        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                        {
                            TargetHost = sni,
                            ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11 },
                        }, timeout.Token).ConfigureAwait(false);
                        return ssl;
                    }
                    catch
                    {
                        await ssl.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }
                }
                catch (Exception ex)
                {
                    socket.Dispose();
                    ct.ThrowIfCancellationRequested();
                    lastError = ex;
                }
            }
        }

        throw new HttpRequestException("无法连接目标网站的可用地址。", lastError);
    }

    internal static bool IsValidUpstreamCertificate(
        X509Certificate2 certificate, SslPolicyErrors errors, string host, string destination, string sni)
        => (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) == SslPolicyErrors.None
           && (certificate.MatchesHostname(host) || certificate.MatchesHostname(destination) || certificate.MatchesHostname(sni));

    private sealed class TlsTransport : DelegatingHandler
    {
        public TlsTransport(HttpMessageHandler inner) : base(inner) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var original = request.RequestUri!;
            request.Headers.Host = original.Host;
            request.RequestUri = new UriBuilder(original) { Scheme = "http", Port = 443 }.Uri;
            return base.SendAsync(request, cancellationToken);
        }
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        if (DnsCache.TryGetValue(host, out var cached) && cached.Expiry > DateTime.UtcNow)
            return cached.Addresses;

        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
        foreach (var server in new[] { "https://dns.alidns.com/resolve", "https://doh.pub/dns-query", "https://cloudflare-dns.com/dns-query" })
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, server + "?name=" + Uri.EscapeDataString(host) + "&type=A");
                request.Headers.Accept.ParseAdd("application/dns-json");
                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (!data.RootElement.TryGetProperty("Answer", out var answer)) continue;
                var addresses = answer.EnumerateArray()
                    .Where(a => a.GetProperty("type").GetInt32() == 1)
                    .Select(a => IPAddress.Parse(a.GetProperty("data").GetString()!))
                    .Where(IsPublicAddress)
                    .ToArray();
                if (addresses.Length == 0) continue;
                DnsCache[host] = (DateTime.UtcNow.AddMinutes(3), addresses);
                return addresses;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException)
            {
                ct.ThrowIfCancellationRequested();
            }
        }

        // hosts 里已经有 127.0.0.1，这里只认公网地址，避免把自己解析出来。
        try
        {
            var addresses = (await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false)).Where(IsPublicAddress).ToArray();
            if (addresses.Length > 0) return addresses;
        }
        catch (SocketException) { }
        throw new HttpRequestException("安全 DNS 解析失败：" + host);
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
            || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal) return false;
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? bytes[0] is not (0 or 10 or 127) && bytes[0] < 224
              && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
              && !(bytes[0] == 192 && bytes[1] == 168)
              && !(bytes[0] == 169 && bytes[1] == 254)
            : (bytes[0] & 0xfe) != 0xfc && bytes[0] != 0xff;
    }
}
