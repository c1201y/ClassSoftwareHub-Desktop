using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 给元素挂「Offset 隐式动画」（2026-12-27）：元素被布局挪位时（典型是常用工具窗口 Rail
/// 导航选中后文字收起、图标随之重新居中）按 400ms 补间滑过去，而不是瞬移。
/// 做法照 DevWinUI 的 ImplicitOffsetAnimationHelper（只保留偏移这一项）。
/// </summary>
public static class ImplicitOffsetAnimation
{
    public static readonly DependencyProperty EnableProperty =
        DependencyProperty.RegisterAttached(
            "Enable",
            typeof(bool),
            typeof(ImplicitOffsetAnimation),
            new PropertyMetadata(false, OnEnableChanged));

    public static void SetEnable(UIElement element, bool value) => element.SetValue(EnableProperty, value);

    public static bool GetEnable(UIElement element) => (bool)element.GetValue(EnableProperty);

    private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;

        element.Loaded += (_, _) =>
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                var compositor = visual.Compositor;
                var animation = compositor.CreateVector3KeyFrameAnimation();
                animation.Target = "Offset";
                animation.Duration = TimeSpan.FromMilliseconds(400);
                animation.InsertExpressionKeyFrame(1f, "this.FinalValue");
                var implicitAnimations = compositor.CreateImplicitAnimationCollection();
                implicitAnimations["Offset"] = animation;
                visual.ImplicitAnimations = implicitAnimations;
            }
            catch (Exception ex)
            {
                // 纯观感动画，失败不影响导航
                AppLog.Swallow("nav", "Core/ImplicitOffsetAnimation.cs:OnEnableChanged", ex);
            }
        };
    }
}
