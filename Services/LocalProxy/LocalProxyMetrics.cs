using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>本地反代的计数（v1.3 开发清单 11）：只存「资源类别 × 线路」的聚合数字，不记录 URL 与令牌。</summary>
public sealed class LocalProxyMetrics
{
    public static LocalProxyMetrics Current { get; } = new();

    public sealed class Bucket
    {
        public long Requests { get; set; }
        public long Success { get; set; }
        public long Failure { get; set; }
        public long Bytes { get; set; }
        public long FirstByteMs { get; set; }
        public long TotalMs { get; set; }
        public long Retries { get; set; }
        public long CircuitBreaker { get; set; }
        public long DirectFallbacks { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);

    private Bucket GetLocked(string resourceClass, string route)
    {
        var key = resourceClass + "|" + route;
        if (!_buckets.TryGetValue(key, out var bucket))
        {
            bucket = new Bucket();
            _buckets[key] = bucket;
        }
        return bucket;
    }

    public void Request(string resourceClass, string route)
    {
        lock (_gate) GetLocked(resourceClass, route).Requests++;
    }

    public void Success(string resourceClass, string route, long bytes, double firstByteMs, double totalMs)
    {
        lock (_gate)
        {
            var b = GetLocked(resourceClass, route);
            b.Success++;
            b.Bytes += Math.Max(0, bytes);
            b.FirstByteMs += (long)Math.Max(0, firstByteMs);
            b.TotalMs += (long)Math.Max(0, totalMs);
        }
    }

    public void Failure(string resourceClass, string route)
    {
        lock (_gate) GetLocked(resourceClass, route).Failure++;
    }

    public void Retry(string resourceClass, string route)
    {
        lock (_gate) GetLocked(resourceClass, route).Retries++;
    }

    public void BreakerTrip(string resourceClass, string route)
    {
        lock (_gate) GetLocked(resourceClass, route).CircuitBreaker++;
    }

    public void DirectFallback(string resourceClass, string route)
    {
        lock (_gate) GetLocked(resourceClass, route).DirectFallbacks++;
    }

    public void Reset()
    {
        lock (_gate) _buckets.Clear();
    }

    /// <summary>全部桶的合计（页面「流量统计」卡片用）。</summary>
    public sealed record Totals(
        long Requests, long Success, long Failure, long Bytes,
        long Retries, long CircuitBreaker, long DirectFallbacks,
        double AvgFirstByteMs, double AvgTotalMs);

    public Totals GetTotals()
    {
        lock (_gate)
        {
            long requests = 0, success = 0, failure = 0, bytes = 0, retries = 0, breaker = 0, fallback = 0, firstSum = 0, totalSum = 0;
            foreach (var bucket in _buckets.Values)
            {
                requests += bucket.Requests;
                success += bucket.Success;
                failure += bucket.Failure;
                bytes += bucket.Bytes;
                retries += bucket.Retries;
                breaker += bucket.CircuitBreaker;
                fallback += bucket.DirectFallbacks;
                firstSum += bucket.FirstByteMs;
                totalSum += bucket.TotalMs;
            }
            var avgFirst = success > 0 ? firstSum / (double)success : 0;
            var avgTotal = success > 0 ? totalSum / (double)success : 0;
            return new Totals(requests, success, failure, bytes, retries, breaker, fallback, avgFirst, avgTotal);
        }
    }

    public string Export()
    {
        var sb = new StringBuilder();
        lock (_gate)
        {
            if (_buckets.Count == 0)
            {
                sb.AppendLine("（暂无数据）");
                return sb.ToString();
            }

            foreach (var pair in _buckets.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var b = pair.Value;
                var first = b.Success > 0 ? (b.FirstByteMs / (double)b.Success).ToString("0", CultureInfo.InvariantCulture) : "-";
                var total = b.Success > 0 ? (b.TotalMs / (double)b.Success).ToString("0", CultureInfo.InvariantCulture) : "-";
                sb.AppendLine($"{pair.Key} | 请求 {b.Requests} | 成功 {b.Success} | 失败 {b.Failure} | 首包 {first} ms | 总耗时 {total} ms | 重试 {b.Retries} | 熔断 {b.CircuitBreaker} | 直连回落 {b.DirectFallbacks} | 字节 {b.Bytes}");
            }
        }
        return sb.ToString();
    }

    /// <summary>写到本机数据目录（不上传），返回文件路径。</summary>
    public string? SaveSnapshot()
    {
        try
        {
            var path = Path.Combine(AppPaths.DataDir, "local-proxy-metrics.json");
            var rows = Snapshot();
            File.WriteAllText(path, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
            return path;
        }
        catch (Exception ex)
        {
            AppLog.Warn("local-proxy", "指标快照写盘失败：" + ex.Message);
            return null;
        }
    }

    public sealed record Row(string Key, Bucket Values);

    public IReadOnlyList<Row> Snapshot()
    {
        lock (_gate)
        {
            return _buckets.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new Row(p.Key, p.Value))
                .ToList();
        }
    }
}