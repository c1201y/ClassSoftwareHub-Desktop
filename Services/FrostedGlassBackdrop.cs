using System;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinRT;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 「磨砂玻璃」背景（2026-12-26 加，参照 TubaTools「窗口材质 → 亚克力 · 磨砂玻璃」）：
/// 用 <see cref="DesktopAcrylicController"/> 自定义色调与明度不透明度，比 WinUI 自带
/// <see cref="DesktopAcrylicBackdrop"/> 的系统默认亚克力更沉稳、不泛白。
///
/// ⚠️ 项目历史坑：窗口构造早期挂 controller 会静默失败（窗口死黑），所以必须等
/// <see cref="FrameworkElement.Loaded"/> 之后再挂载；挂载前先清掉 SystemBackdrop。
/// 配置对象按 TubaTools 的做法订阅 Activated / ActualThemeChanged / Closed，
/// 任何异常都释放控制器并退回纯色，不让启动崩掉。
/// </summary>
public static class FrostedGlassBackdrop
{
    private sealed class Context : IDisposable
    {
        public required Window Window { get; init; }
        public required DesktopAcrylicController Controller { get; init; }
        public required SystemBackdropConfiguration Configuration { get; init; }
        public FrameworkElement? Root { get; init; }
        public bool IsDisposed { get; private set; }

        public void OnActivated(object sender, WindowActivatedEventArgs args)
        {
            if (IsDisposed) return;
            Configuration.IsInputActive = args.WindowActivationState != WindowActivationState.Deactivated;
        }

        public void OnThemeChanged(FrameworkElement sender, object args)
        {
            if (IsDisposed) return;
            Configuration.Theme = BackdropTheme(sender.ActualTheme);
            ApplyTint(Controller, sender.ActualTheme);
        }

        public void OnClosed(object sender, WindowEventArgs args)
        {
            Remove(Window);
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            Window.Activated -= OnActivated;
            Window.Closed -= OnClosed;
            if (Root is not null) Root.ActualThemeChanged -= OnThemeChanged;
            Controller.Dispose();
        }
    }

    private static readonly Dictionary<Window, Context> _contexts = [];

    /// <summary>
    /// 按主题取色调。2026-12-26 Nick 实机指定：TintOpacity 0%、LuminosityOpacity 60%，
    /// 即不加色调层（避免灰白或死黑、保留壁纸原有色彩），只由亮度层控制磨砂透度。
    /// TintColor 仍保留给 FallbackColor 兜底。
    /// </summary>
    private static (Color Tint, float TintOpacity, float LuminosityOpacity) Parameters(ElementTheme theme)
    {
        var dark = theme == ElementTheme.Dark
            || (theme == ElementTheme.Default && IsSystemDark());
        return dark
            ? (Color.FromArgb(255, 28, 28, 28), 0.00f, 0.60f)
            : (Color.FromArgb(255, 243, 243, 243), 0.00f, 0.60f);
    }

    private static bool IsSystemDark()
    {
        var setting = App.Settings.Current.Theme ?? "";
        return setting.Equals("dark", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(setting) || setting.Equals("system", StringComparison.OrdinalIgnoreCase))
               && Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    private static SystemBackdropTheme BackdropTheme(ElementTheme theme) => theme switch
    {
        ElementTheme.Dark => SystemBackdropTheme.Dark,
        ElementTheme.Light => SystemBackdropTheme.Light,
        _ => IsSystemDark() ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light
    };

    private static void ApplyTint(DesktopAcrylicController controller, ElementTheme theme)
    {
        var (tint, tintOpacity, luminosityOpacity) = Parameters(theme);
        controller.TintColor = tint;
        controller.TintOpacity = tintOpacity;
        controller.LuminosityOpacity = luminosityOpacity;
        controller.FallbackColor = Color.FromArgb(255, tint.R, tint.G, tint.B);
    }

    /// <summary>挂载磨砂玻璃；窗口内容尚未 Loaded 时延迟到 Loaded，避免早期挂载死黑。</summary>
    public static void Apply(Window win, Panel? root = null)
    {
        Remove(win);
        if (!DesktopAcrylicController.IsSupported())
        {
            BackdropHost.Apply(win, root, "solid");
            return;
        }

        var fe = root as FrameworkElement ?? win.Content as FrameworkElement;
        if (fe is null || !fe.IsLoaded)
        {
            // 加载完成前先用系统自带亚克力过渡，绝不留下透明/黑底
            try { win.SystemBackdrop = new DesktopAcrylicBackdrop(); } catch { }
            if (fe is not null)
            {
                void OnLoaded(object sender, RoutedEventArgs e)
                {
                    fe.Loaded -= OnLoaded;
                    if (App.Settings.Current.Backdrop == "frosted") Attach(win, fe);
                }
                fe.Loaded += OnLoaded;
            }
            return;
        }

        Attach(win, fe);
    }

    private static void Attach(Window win, FrameworkElement? root)
    {
        try
        {
            win.SystemBackdrop = null;
            if (root is Panel panel) panel.Background = null;

            var controller = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Base };
            var theme = root?.ActualTheme ?? ElementTheme.Default;
            var configuration = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = BackdropTheme(theme)
            };
            ApplyTint(controller, theme);
            controller.AddSystemBackdropTarget(win.As<ICompositionSupportsSystemBackdrop>());
            controller.SetSystemBackdropConfiguration(configuration);

            var context = new Context
            {
                Window = win,
                Controller = controller,
                Configuration = configuration,
                Root = root
            };
            _contexts[win] = context;
            win.Activated += context.OnActivated;
            win.Closed += context.OnClosed;
            if (root is not null) root.ActualThemeChanged += context.OnThemeChanged;
        }
        catch (Exception ex)
        {
            Remove(win);
            Core.AppLog.Warn("shell", "磨砂玻璃挂载失败，降级纯色：" + ex.Message);
            BackdropHost.Apply(win, root as Panel, "solid");
        }
    }

    /// <summary>移除窗口上的磨砂玻璃控制器（切到别的背景档或关窗时调用）。</summary>
    public static void Remove(Window win)
    {
        if (_contexts.Remove(win, out var context)) context.Dispose();
    }
}
