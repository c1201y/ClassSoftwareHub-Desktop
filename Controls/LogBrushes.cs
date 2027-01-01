using ClassSoftwareHub.Desktop.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Controls;

internal static class LogBrushes
{
    // ── 级别配色（SystemFillColor* 只能代码查表，§D-3） ──────

    private static Brush? _debugBrush, _infoBrush, _warningBrush, _errorBrush, _neutralBrush;

    public static Brush BrushOf(LogLevel level) => level switch
    {
        LogLevel.Debug => _debugBrush ??= Look("TextFillColorTertiaryBrush"),
        LogLevel.Warning => _warningBrush ??= Look("SystemFillColorCautionBrush"),
        LogLevel.Error => _errorBrush ??= Look("SystemFillColorCriticalBrush"),
        _ => _infoBrush ??= Look("TextFillColorSecondaryBrush"),
    };

    /// <summary>「全部」这类不带级别的强调色。</summary>
    public static Brush NeutralBrush => _neutralBrush ??= Look("TextFillColorPrimaryBrush");

    /// <summary>
    /// 按 key 取主题画刷。⚠️ 这是取 <c>SystemFillColor*</c> / <c>ControlFillColor*</c>
    /// 这类"主题字典里的画刷"的**唯一**门路 —— 它们不能在 XAML 里按项取（§D-3），
    /// 也不能在代码里用 <c>new SolidColorBrush(写死 RGB)</c> 顶（§2）。
    /// </summary>
    public static Brush Look(string key)
    {
        try
        {
            if (Application.Current?.Resources is { } res)
            {
                if (res.TryGetValue(key, out var value) && value is Brush b) return b;
                if (res[key] is Brush fallback) return fallback;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow(nameof(LogBrushes), nameof(Look), __ex); }
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, 128, 128, 128));
    }
}
