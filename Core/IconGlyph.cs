using System;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 图标字形里有一类只在 Win11 的 Segoe Fluent Icons 里有、Win10 的 Segoe MDL2 Assets 是空框
/// （例如 ED14 QRCode）。这类字形在这里按系统版本分支：Win11 用原字形，
/// Win10 退到 E7/E8/E9 段内的同义字形，避免空框。
/// </summary>
public static class IconGlyph
{
    private static readonly bool Win11 = DetectWin11();

    private static bool DetectWin11()
    {
        try { return Environment.OSVersion.Version.Build >= 22000; }
        catch { return false; }
    }

    /// <summary>二维码：Win11 用系统 QRCode 字形；Win10 退到点阵方框 E8B3。</summary>
    public static string Qr => Win11 ? "\uED14" : "\uE8B3";
}
