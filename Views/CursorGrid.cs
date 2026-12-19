using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 能设置鼠标指针的 Grid（2026-12-06）。
///
/// <para>
/// <c>UIElement.ProtectedCursor</c> 是 protected 的，只有子类才能写；而 WinUI 3 里
/// 想给某个区域换指针，绕不开这个属性。所以把根容器换成这个子类，暴露一个公开方法，
/// 框选层在「矩形」方式下调 <see cref="SetCursor"/> 给十字光标，其余方式传 null 复原。
/// </para>
/// </summary>
public sealed class CursorGrid : Grid
{
    public void SetCursor(InputCursor? cursor)
    {
        try { ProtectedCursor = cursor; }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("CursorGrid", "Views/CursorGrid.cs:20", __ex); }
    }
}
