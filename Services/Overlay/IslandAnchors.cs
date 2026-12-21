using System;

namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>灵动岛贴哪儿（v1.3 开发清单 17）。存档里存的就是这几个字面量，只能加不能改。</summary>
public static class IslandAnchors
{
    public const string TopCenter = "top-center";
    public const string LeftCenter = "left-center";
    public const string RightCenter = "right-center";
    public const string TopLeft = "top-left";
    public const string TopRight = "top-right";

    public static readonly string[] All = { TopCenter, LeftCenter, RightCenter, TopLeft, TopRight };

    /// <summary>认不出的值（老配置 / 手改坏）一律回「顶部居中」。</summary>
    public static string Normalize(string? value) => value is TopCenter or LeftCenter or RightCenter or TopLeft or TopRight
        ? value!
        : TopCenter;

    public static string DisplayName(string anchor) => Normalize(anchor) switch
    {
        LeftCenter => "左侧居中",
        RightCenter => "右侧居中",
        TopLeft => "左上角",
        TopRight => "右上角",
        _ => "顶部居中",
    };

    /// <summary>工作区（物理像素）＋窗口尺寸（物理像素）→ 窗口左上角。五锚点共用这一个算式。</summary>
    public static (int X, int Y) Place(string anchor, int workX, int workY, int workW, int workH, int winW, int winH)
    {
        return Normalize(anchor) switch
        {
            LeftCenter => (workX, workY + (workH - winH) / 2),
            RightCenter => (workX + workW - winW, workY + (workH - winH) / 2),
            TopLeft => (workX, workY),
            TopRight => (workX + workW - winW, workY),
            _ => (workX + (workW - winW) / 2, workY),
        };
    }

    /// <summary>把窗口左上角夹回工作区（换分辨率 / 拔显示器后别落到屏幕外）。</summary>
    public static (int X, int Y) Clamp(int x, int y, int winW, int winH, int workX, int workY, int workW, int workH)
    {
        var maxX = Math.Max(workX, workX + workW - winW);
        var maxY = Math.Max(workY, workY + workH - winH);
        return (Math.Clamp(x, workX, maxX), Math.Clamp(y, workY, maxY));
    }
}