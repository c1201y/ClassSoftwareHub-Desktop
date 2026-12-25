using System;
using System.Globalization;
using Windows.Graphics;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// U 盘物理接口在屏幕上的位置（2026-12-26 加）：落在屏幕四边之一上的某一点。
/// <see cref="Edge"/> 取 left / right / top / bottom，<see cref="Ratio"/> 是沿边 0~1 的比例
/// （左右边按纵向从上到下，上下边按横向从左到右）。
/// </summary>
public readonly record struct UsbPortLocation(string Edge, double Ratio)
{
    public string EdgeLabel => Edge switch
    {
        "top" => "上边",
        "left" => "左边",
        "right" => "右边",
        _ => "下边",
    };

    public string DisplayText => $"{EdgeLabel} {Math.Round(Math.Clamp(Ratio, 0, 1) * 100):0}%";
}

/// <summary>USB 接口位置设置值的解析 / 序列化 / 换算成屏幕像素。</summary>
public static class UsbPortPositions
{
    /// <summary>默认：屏幕下边靠右（教室大屏常见的 USB 口位置，图里箭头指的地方）。</summary>
    public const string Default = "bottom:0.84";

    public static UsbPortLocation Parse(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var parts = raw.Split(':');
            if (parts.Length == 2)
            {
                var edge = parts[0].Trim().ToLowerInvariant();
                if (edge is "left" or "right" or "top" or "bottom" &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio))
                {
                    return new UsbPortLocation(edge, Math.Clamp(ratio, 0.0, 1.0));
                }
            }
        }

        return ParseDefault();
    }

    private static UsbPortLocation ParseDefault()
    {
        var idx = Default.IndexOf(':');
        return new UsbPortLocation(
            Default[..idx],
            double.Parse(Default[(idx + 1)..], CultureInfo.InvariantCulture));
    }

    public static string Format(string edge, double ratio)
    {
        var e = edge is "left" or "right" or "top" or "bottom" ? edge : "bottom";
        return $"{e}:{Math.Clamp(ratio, 0.0, 1.0).ToString("0.###", CultureInfo.InvariantCulture)}";
    }

    public static string Format(UsbPortLocation location) => Format(location.Edge, location.Ratio);

    /// <summary>按屏幕矩形（物理像素）算出接口点的屏幕像素坐标（贴在屏幕边上）。</summary>
    public static (int X, int Y) ToScreenPixel(UsbPortLocation location, RectInt32 bounds)
    {
        var ratio = Math.Clamp(location.Ratio, 0.0, 1.0);
        var w = Math.Max(1, bounds.Width);
        var h = Math.Max(1, bounds.Height);

        return location.Edge switch
        {
            "left" => (bounds.X, bounds.Y + (int)Math.Round(ratio * (h - 1))),
            "right" => (bounds.X + w - 1, bounds.Y + (int)Math.Round(ratio * (h - 1))),
            "top" => (bounds.X + (int)Math.Round(ratio * (w - 1)), bounds.Y),
            _ => (bounds.X + (int)Math.Round(ratio * (w - 1)), bounds.Y + h - 1),
        };
    }
}
