using System;

namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>
/// 灵动岛「按住 1.25 秒才算长按，提前松手算单击」的判定（v1.3 开发清单 18）。
///
/// 纯逻辑 + 注入时钟，不碰 UI：页面上的指针事件只负责喂 <see cref="Down"/> / <see cref="Move"/> /
/// <see cref="Up"/>，到点用 <see cref="Due"/> 问一句「够了没」。这样阈值能离线测，不用真等一秒多。
/// </summary>
public sealed class LongPressGate
{
    public const int HoldMs = 1250;

    /// <summary>手指 / 指针抖出去这么多像素就当「想拖走」，不算长按也不算单击。</summary>
    public const double MoveSlop = 10;

    private readonly Func<long> _now;
    private double _x, _y;
    private long _downAt;
    private bool _pressed;
    private bool _fired;

    public LongPressGate(Func<long>? now = null) => _now = now ?? (() => Environment.TickCount64);

    public bool IsPressed => _pressed;

    /// <summary>已经报了长按、还没松手。</summary>
    public bool Fired => _fired;

    public void Down(double x, double y)
    {
        _x = x;
        _y = y;
        _downAt = _now();
        _pressed = true;
        _fired = false;
    }

    /// <summary>移动：挪出阈值就取消这次按下（返回 false）。</summary>
    public bool Move(double x, double y)
    {
        if (!_pressed) return false;
        if (Math.Abs(x - _x) > MoveSlop || Math.Abs(y - _y) > MoveSlop)
        {
            _pressed = false;
            return false;
        }
        return true;
    }

    /// <summary>到点检查：满 1.25 秒还没松手 → 触发长按（只触发一次）。</summary>
    public bool Due()
    {
        if (!_pressed || _fired) return false;
        if (_now() - _downAt < HoldMs) return false;
        _fired = true;
        _pressed = false;
        return true;
    }

    /// <summary>松手：返回 true = 单击（没到 1.25 秒、也没被取消 / 移出）。</summary>
    public bool Up()
    {
        if (!_pressed) return false;
        _pressed = false;
        return _now() - _downAt < HoldMs;
    }

    public void Cancel() => _pressed = false;
}