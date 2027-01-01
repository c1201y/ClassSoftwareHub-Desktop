using System;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Controls;

// 每个窗口各有一份，不能静态持有定时器或页面回调。
internal sealed class LogListBehavior
{
    private DispatcherQueueTimer? _timer;
    private Action? _follow;

    internal void Start(DispatcherQueue? queue, int milliseconds, Action follow)
    {
        Stop();
        if (queue == null) return;
        _follow = follow;
        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _timer.Tick += Tick;
        _timer.Start();
    }

    private void Tick(DispatcherQueueTimer timer, object args)
    {
        if (ReferenceEquals(timer, _timer)) _follow?.Invoke();
    }

    internal void Stop()
    {
        _follow = null;
        var timer = _timer;
        _timer = null;
        if (timer == null) return;
        try { timer.Tick -= Tick; timer.Stop(); }
        catch (Exception ex) { AppLog.Swallow(nameof(LogListBehavior), nameof(Stop), ex); }
    }

    internal static ScrollViewer? FindDescendantScrollViewer(DependencyObject? node)
    {
        while (node is not null)
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is ScrollViewer sv) return sv;
                var deep = FindDescendantScrollViewer(child);
                if (deep is not null) return deep;
            }
            return null;
        }
        return null;
    }

    internal static void Paint(ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LogEntry entry) return;

        if (args.ItemContainer.ContentTemplateRoot is Grid root)
        {
            var brush = LogBrushes.BrushOf(entry.Level);
            if (root.FindName("LevelIcon") is FontIcon icon) icon.Foreground = brush;
            if (root.FindName("LevelLabel") is TextBlock text) text.Foreground = brush;
        }
    }
}
