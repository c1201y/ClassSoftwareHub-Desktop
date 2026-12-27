using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 全圆角主操作按钮的按压回弹：按下缩到 0.92，松开用弹性缓动弹回 1.0，给出更明确的触感反馈。
/// 用法：&lt;Button core:PressBounce.Enabled="True" ... /&gt;（只给全圆角大按钮挂，别铺到全站）。
/// </summary>
public static class PressBounce
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PressBounce), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

    private static readonly ConditionalWeakTable<Button, Storyboard> Running = new();

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button) return;
        if ((bool)e.NewValue)
        {
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
            button.PointerPressed += OnPressed;
            button.PointerReleased += OnReleased;
            button.PointerCanceled += OnCanceled;
            button.IsEnabledChanged += OnEnabledStateChanged;
        }
        else
        {
            button.PointerPressed -= OnPressed;
            button.PointerReleased -= OnReleased;
            button.PointerCanceled -= OnCanceled;
            button.IsEnabledChanged -= OnEnabledStateChanged;
            if (Running.TryGetValue(button, out var old)) old.Stop();
            button.RenderTransform = null;
        }
    }

    private static void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button b && b.IsEnabled)
            Animate(b, 0.92, 90, new QuadraticEase { EasingMode = EasingMode.EaseOut });
    }

    private static void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button b)
            Animate(b, 1.0, 380, new ElasticEase { Oscillations = 1, Springiness = 3 });
    }

    private static void OnCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button b)
            Animate(b, 1.0, 180, new QuadraticEase { EasingMode = EasingMode.EaseOut });
    }

    private static void OnEnabledStateChanged(object d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Button b && !b.IsEnabled)
            Animate(b, 1.0, 160, null);
    }

    private static void Animate(Button button, double target, int ms, EasingFunctionBase? ease)
    {
        if (button.RenderTransform is not ScaleTransform)
        {
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
        }

        if (Running.TryGetValue(button, out var previous)) previous.Stop();

        var sb = new Storyboard();
        var sx = new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = ease,
        };
        var sy = new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = ease,
        };
        Storyboard.SetTarget(sx, button);
        Storyboard.SetTargetProperty(sx, "(UIElement.RenderTransform).(ScaleTransform.ScaleX)");
        Storyboard.SetTarget(sy, button);
        Storyboard.SetTargetProperty(sy, "(UIElement.RenderTransform).(ScaleTransform.ScaleY)");
        sb.Children.Add(sx);
        sb.Children.Add(sy);
        Running.AddOrUpdate(button, sb);
        sb.Begin();
    }
}
