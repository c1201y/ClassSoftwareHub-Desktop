using System;

namespace ClassSoftwareHub.Desktop.Core;

// 传入物理像素。保留负坐标、旧版负比例居中以及等距时左、右、上、下的优先级。
internal readonly record struct SidebarGeometry(int X, int Y, int Width, int Height)
{
    internal static double Ratio(double position, int free) =>
        free <= 0 ? 0.5 : Math.Clamp(position / free, 0, 1);

    internal string Nearest(double cx, double cy, bool allowHorizontal)
    {
        var left = Math.Abs(cx - X);
        var right = Math.Abs(X + Width - cx);
        var vertical = left <= right ? "left" : "right";
        if (!allowHorizontal) return vertical;
        var top = Math.Abs(cy - Y);
        var bottom = Math.Abs(Y + Height - cy);
        if (Math.Min(left, right) <= Math.Min(top, bottom)) return vertical;
        return top <= bottom ? "top" : "bottom";
    }

    internal (int X, int Y) Position(string edge, int width, int height, double ratio, int gap)
    {
        var flat = edge is "top" or "bottom";
        var free = Math.Max(0, flat ? Width - width : Height - height);
        var offset = ratio < 0 ? free / 2.0 : Math.Clamp(ratio * free, 0, free);
        var along = (int)Math.Round((flat ? X : Y) + offset);
        return edge switch
        {
            "left" => (X + gap, along),
            "top" => (along, Y + gap),
            "bottom" => (along, Y + Height - height - gap),
            _ => (X + Width - width - gap, along)
        };
    }

    internal static bool SampleDrag(int index) => index <= 3 || index % 30 == 0;
}
