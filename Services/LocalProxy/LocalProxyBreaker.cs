using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>线路熔断（v1.3 开发清单 08）：连续失败就停一会儿，到点放一个探针；探针成功能恢复。</summary>
public sealed class LocalProxyBreaker
{
    public const int FailureThreshold = 3;
    private static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(30);

    private sealed class State
    {
        public int Failures;
        public DateTime OpenUntil;
        public bool Probing;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);

    /// <summary>放不放行这次请求（熔断打开时只允许到期的那个探针）。</summary>
    public bool TryEnter(string route)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(route, out var state)) return true;
            if (state.OpenUntil == default) return true;

            var now = DateTime.UtcNow;
            if (now < state.OpenUntil) return false;

            if (state.Probing) return false;

            state.Probing = true;
            state.OpenUntil = now.AddSeconds(5);
            return true;
        }
    }

    public void Success(string route)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(route, out var state)) return;
            state.Failures = 0;
            state.OpenUntil = default;
            state.Probing = false;
        }
    }

    /// <summary>记一次失败；返回这次是否触发了熔断（给指标用）。</summary>
    public bool Failure(string route)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(route, out var state))
            {
                state = new State();
                _states[route] = state;
            }

            state.Failures++;
            if (state.Probing || state.Failures >= FailureThreshold)
            {
                state.OpenUntil = DateTime.UtcNow + OpenFor;
                state.Probing = false;
                return true;
            }
            return false;
        }
    }
}