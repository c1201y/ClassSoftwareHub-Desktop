using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClassSoftwareHub.Desktop.Services;

internal static class SubmissionTransport
{
    internal readonly record struct Reply(bool Success, string? Message, string? Error);

    // 由入口传入带 AuthHandler 的客户端。服务端明确拒绝时终止，避免重复提交。
    internal static async Task<(Reply? reply, string? endpoint)> PostAsync(
        HttpClient client, IEnumerable<string> endpoints, int timeoutMs, Dictionary<string, object?> payload)
    {
        foreach (var baseUrl in endpoints)
        {
            try
            {
                using var cts = new CancellationTokenSource(timeoutMs);
                using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(baseUrl + "/api/submit", content, cts.Token);
                var text = await response.Content.ReadAsStringAsync(cts.Token);

                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                var hasDecision = root.TryGetProperty("success", out var success) &&
                    success.ValueKind is JsonValueKind.True or JsonValueKind.False;
                var hasError = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String;
                if (!hasDecision && !hasError) continue;   // 不是提交接口的响应（回源还没生效时会返回 nginx 错误页）

                var message = root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString() : null;
                var accepted = response.IsSuccessStatusCode && hasDecision && success.ValueKind == JsonValueKind.True;
                return (new Reply(accepted, message, hasError ? err.GetString() : accepted ? null : message), baseUrl);
            }
            catch
            {
                // 连不上 / 超时 / 响应不是 JSON → 换下一个入口
            }
        }
        return (null, null);
    }
}
