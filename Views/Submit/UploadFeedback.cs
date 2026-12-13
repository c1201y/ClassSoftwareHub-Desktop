using System;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Desktop.Views.Submit;

/// <summary>
/// 一次上传的进度文案计算：按相邻两次进度采样估速度，再推出剩余时间。
/// 每个上传位（一张下载卡 / 一张预览图 / 一个图标）建一个实例，进度回调里调 <see cref="Format"/>。
/// ⛔ 只能在 UI 线程上调：内部状态没有加锁，Progress 回调本身就串行地回到 UI 线程。
/// </summary>
internal static class UploadFeedback
{
    public sealed class Meter
    {
        private long _lastTicks;
        private long _lastSent;
        private double _speed;
        private bool _hasLast;

        public string Format(UploadProgress p)
        {
            var now = Environment.TickCount64;

            if (_hasLast)
            {
                var seconds = (now - _lastTicks) / 1000.0;
                // 采样间隔太短时先不结算，把字节攒到下一个窗口，速度才不会跳成 0 或爆表
                if (seconds >= 0.3)
                {
                    var instant = Math.Max(0, p.Sent - _lastSent) / seconds;
                    _speed = _speed <= 0 ? instant : _speed * 0.7 + instant * 0.3;
                    _lastTicks = now;
                    _lastSent = p.Sent;
                }
            }
            else
            {
                _lastTicks = now;
                _lastSent = p.Sent;
                _hasLast = true;
            }

            var text = $"正在上传 {HumanSize(p.Sent)} / {HumanSize(p.Total)}（{p.Fraction * 100:0}%）";
            if (_speed > 1) text += $" · {HumanSize((long)_speed)}/s";
            if (_speed > 1 && p.Total > p.Sent)
            {
                var remain = TimeSpan.FromSeconds((p.Total - p.Sent) / _speed);
                text += remain.TotalMinutes >= 1
                    ? $" · 剩余约 {remain.TotalMinutes:0} 分钟"
                    : $" · 剩余不足 1 分钟";
            }
            return text;
        }
    }

    private static string HumanSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / 1073741824.0:0.##} GB",
        >= 1L << 20 => $"{bytes / 1048576.0:0.#} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0.#} KB",
        _ => bytes + " B",
    };
}
