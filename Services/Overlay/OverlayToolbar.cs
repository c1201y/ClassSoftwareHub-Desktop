using System;
using System.Collections.Generic;
using System.Linq;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>
/// 灵动岛 / 悬浮按钮展开后的工具栏（v1.3 开发清单 19、21）。
///
/// 用的就是侧栏那份数据（<see cref="AppSettings.SidebarModuleIds"/> / <see cref="AppSettings.PinnedApps"/>），
/// 点的也是同一套命令（<see cref="TeachingActions"/>、<see cref="Views.ToolPaletteWindow"/>、
/// <see cref="PinnedAppLauncher"/>…）—— ⛔ 不要再抄一份工具清单。
/// </summary>
public static class OverlayToolbar
{
    private const int Columns = 4;

    /// <summary>有个菜单（Flyout）正弹着时，岛/按钮别因为「窗口失活」把自己收掉。</summary>
    public static bool PopupOpen { get; private set; }

    /// <summary>把工具栏塞进 <paramref name="host"/>。<paramref name="collapse"/> 是「点了要切换到别的窗口时，把工具栏收起来」。</summary>
    public static void Fill(StackPanel host, Action collapse)
    {
        host.Children.Clear();
        var s = App.Settings.Current;

        var modules = new List<SidebarModule>();
        foreach (var id in s.SidebarModuleIds ?? Array.Empty<string>())
        {
            if (SidebarModules.Find(id) is { } m) modules.Add(m);
        }

        var pinnedModule = modules.FirstOrDefault(m => m.Kind == SidebarModuleKinds.Pinned);
        if (pinnedModule is not null) modules.Remove(pinnedModule);

        if (modules.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = "还没选模块，去「侧边布局」挑几个",
                FontSize = 11,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 4, 4, 4),
            });
        }
        else
        {
            host.Children.Add(SectionTitle("工具"));
            host.Children.Add(BuildGrid(modules, collapse));
        }

        if (pinnedModule is not null)
        {
            PinnedAppLauncher.EnsureIds();
            var apps = s.PinnedApps ?? new List<PinnedApp>();
            if (apps.Count > 0)
            {
                host.Children.Add(SectionTitle("快捷应用"));
                host.Children.Add(BuildPinnedGrid(apps, collapse));
            }
        }

        host.Children.Add(new Border
        {
            Height = 1,
            Background = ThemeBrush.Get(null, "DividerStrokeColorDefaultBrush"),
            Opacity = 0.6,
            Margin = new Thickness(0, 2, 0, 2),
        });

        // 操作按钮：跟侧栏底部那几个一个意思（这里只留最用得上的「打开主界面」和「收起」）
        var ops = new Grid { ColumnSpacing = 4 };
        ops.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ops.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var openMain = ActionButton("\uE80F", "打开主界面", "打开应用主界面");
        openMain.HorizontalAlignment = HorizontalAlignment.Stretch;
        openMain.Click += (_, _) => { collapse(); App.MainWindow?.ShowFromTray(); };

        var close = ActionButton("\uE71A", "收起", "收起工具栏");
        close.HorizontalAlignment = HorizontalAlignment.Stretch;
        close.Click += (_, _) => collapse();

        Grid.SetColumn(openMain, 0);
        Grid.SetColumn(close, 1);
        ops.Children.Add(openMain);
        ops.Children.Add(close);
        host.Children.Add(ops);
    }

    // ── 两块网格 ─────────────────────────────────────────────

    private static Grid BuildGrid(List<SidebarModule> modules, Action collapse)
    {
        var grid = NewGrid(modules.Count);
        for (var i = 0; i < modules.Count; i++)
        {
            var m = modules[i];
            var b = TileButton(m.Glyph, m.ShortName, m.Hint);
            b.Click += (_, _) => RunModule(m, b, collapse);
            Grid.SetRow(b, i / Columns);
            Grid.SetColumn(b, i % Columns);
            grid.Children.Add(b);
        }
        return grid;
    }

    private static Grid BuildPinnedGrid(List<PinnedApp> apps, Action collapse)
    {
        var grid = NewGrid(apps.Count);
        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var b = TileButton("\uE731", PinnedAppLauncher.DisplayName(app), "启动 " + PinnedAppLauncher.DisplayName(app));
            b.Click += (_, _) =>
            {
                if (PinnedAppLauncher.Launch(app) is { } error)
                {
                    ShowMessage(b, "快捷应用", error);
                    return;
                }
                collapse();
            };
            Grid.SetRow(b, i / Columns);
            Grid.SetColumn(b, i % Columns);
            grid.Children.Add(b);
        }
        return grid;
    }

    private static Grid NewGrid(int count)
    {
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = Math.Max(1, (count + Columns - 1) / Columns);
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid;
    }

    // ── 小零件 ───────────────────────────────────────────────

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Opacity = 0.65,
        Margin = new Thickness(2, 2, 2, 0),
    };

    private static Button TileButton(string glyph, string label, string? tip)
    {
        var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var b = new Button
        {
            Content = stack,
            MinWidth = 0,
            MinHeight = 52,
            Padding = new Thickness(4, 6, 4, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(b, tip ?? label);
        if (!string.IsNullOrEmpty(tip)) ToolTipService.SetToolTip(b, tip);
        return b;
    }

    private static Button ActionButton(string glyph, string text, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
        row.Children.Add(new TextBlock { Text = text, FontSize = 12 });

        var b = new Button
        {
            Content = row,
            MinWidth = 0,
            MinHeight = 40,
            Padding = new Thickness(8, 6, 8, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(b, text);
        ToolTipService.SetToolTip(b, tip);
        return b;
    }

    // ── 命令（跟侧栏 Tool_Click 一个走向） ──────────────────────

    private static void RunModule(SidebarModule m, Button anchor, Action collapse)
    {
        try
        {
            switch (m.Kind)
            {
                case SidebarModuleKinds.Palette:
                    collapse();
                    Views.ToolPaletteWindow.ShowTool(m.Id);
                    break;

                case SidebarModuleKinds.Page:
                    if (m.Page is null) return;
                    collapse();
                    App.MainWindow?.OpenToolSettings(m.Page);
                    break;

                case SidebarModuleKinds.Window:
                    collapse();
                    OpenWindow(m);
                    break;

                case SidebarModuleKinds.Panel:
                    if (m.Id == "brightness") Views.VolumeWindow.Toggle(Views.VolumeWindow.Target.Brightness);
                    else Views.VolumeWindow.Toggle(Views.VolumeWindow.Target.Volume);
                    break;

                case SidebarModuleKinds.Action:
                    RunAction(m, anchor, collapse);
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("overlay-toolbar", "执行模块失败：" + ex.Message);
        }
    }

    private static void OpenWindow(SidebarModule m)
    {
        if (m.WindowType is { } type && SidebarWindowLauncher.TryShow(type)) return;
        Views.SubjectToolsWindow.ShowTool(m.WindowTool);
    }

    private static void RunAction(SidebarModule m, Button anchor, Action collapse)
    {
        if (m.Id == "security")
        {
            ShowSecurityMenu(anchor, collapse);
            return;
        }

        if (m.Id == "ppttouch")
        {
            ShowPptTouchMenu(anchor, collapse);
            return;
        }

        var hint = TeachingActions.Run(m.Id);
        if (string.IsNullOrEmpty(hint))
        {
            collapse();
            return;
        }

        var asks = TeachingActions.AsksFirst(m.Id);
        ShowHint(anchor, hint, asks ? TeachingActions.ConfirmLabel(m.Id) : "知道了", () =>
        {
            if (asks) TeachingActions.ConfirmPending(m.Id);
            collapse();
        });
    }

    // ── 菜单 / 提示 ──────────────────────────────────────────

    private static void ShowHint(Button anchor, string hint, string okText, Action onOk)
    {
        var lines = hint.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var title = lines.Length > 0 ? lines[0].Trim() : hint;
        var body = lines.Length > 1 ? lines[1].Trim() : null;

        var panel = new StackPanel { Spacing = 10, Width = 260 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(body))
            panel.Children.Add(new TextBlock { Text = body, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });

        var ok = new Button { Content = okText, HorizontalAlignment = HorizontalAlignment.Right, MinHeight = 36 };
        panel.Children.Add(ok);

        var flyout = new Flyout { ShouldConstrainToRootBounds = false, Content = panel };
        ok.Click += (_, _) => { flyout.Hide(); onOk(); };
        Show(anchor, flyout);
    }

    private static void ShowMessage(Button anchor, string title, string message)
    {
        var panel = new StackPanel { Spacing = 8, Width = 250 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 14 });
        panel.Children.Add(new TextBlock { Text = message, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });

        var ok = new Button { Content = "知道了", HorizontalAlignment = HorizontalAlignment.Right, MinHeight = 36 };
        panel.Children.Add(ok);

        var flyout = new Flyout { ShouldConstrainToRootBounds = false, Content = panel };
        ok.Click += (_, _) => flyout.Hide();
        Show(anchor, flyout);
    }

    private static void ShowSecurityMenu(Button anchor, Action collapse)
    {
        var panel = new StackPanel { Width = 200, Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = "安全选项", FontSize = 12, Opacity = 0.7, Margin = new Thickness(12, 8, 12, 6) });
        panel.Children.Add(MenuItem("\uE72E", "锁定电脑", () => TeachingActions.Begin("lock")));
        panel.Children.Add(MenuItem("\uE748", "切换用户", () => TeachingActions.Begin("switchuser")));
        panel.Children.Add(MenuItem("\uE7E8", "注销…", () =>
        {
            var hint = TeachingActions.Run("logout");
            if (string.IsNullOrEmpty(hint)) { collapse(); return; }
            ShowHint(anchor, hint, TeachingActions.ConfirmLabel("logout"), () =>
            {
                TeachingActions.ConfirmPending("logout");
                collapse();
            });
        }));

        var flyout = new Flyout { ShouldConstrainToRootBounds = false, Content = panel };
        Show(anchor, flyout);
    }

    private static void ShowPptTouchMenu(Button anchor, Action collapse)
    {
        var panel = new StackPanel { Width = 248, Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = "PowerPoint 触控", FontSize = 12, Opacity = 0.7, Margin = new Thickness(12, 8, 12, 6) });
        panel.Children.Add(SwitchRow("触控手势", "放映时轻点翻页、上下滑换页", PptTouchSwitch.GestureOn(), PptTouchSwitch.SetGesture));
        panel.Children.Add(SwitchRow("长按菜单", "长按弹出本程序菜单，替代系统右键菜单", PptTouchSwitch.MenuOn(), PptTouchSwitch.SetMenu));

        var flyout = new Flyout { ShouldConstrainToRootBounds = false, Content = panel };
        Show(anchor, flyout);
    }

    private static Button MenuItem(string glyph, string text, Action act)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

        var item = new Button
        {
            Content = row,
            MinHeight = 40,
            Padding = new Thickness(12, 6, 12, 6),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        item.Click += (_, _) =>
        {
            try { act(); } catch (Exception ex) { AppLog.Warn("overlay-toolbar", "菜单项执行失败：" + ex.Message); }
        };
        return item;
    }

    private static Grid SwitchRow(string title, string note, bool initial, Func<bool, bool> apply)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14 });
        text.Children.Add(new TextBlock { Text = note, FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });

        var toggle = new ToggleSwitch
        {
            IsOn = initial,
            MinWidth = 0,
            OnContent = "",
            OffContent = "",
            VerticalAlignment = VerticalAlignment.Center,
        };

        var ready = false;
        toggle.Toggled += (_, _) =>
        {
            if (!ready) return;
            var actual = apply(toggle.IsOn);
            if (actual == toggle.IsOn) return;
            ready = false;
            toggle.IsOn = actual;
            ready = true;
        };
        ready = true;

        var row = new Grid { Margin = new Thickness(12, 4, 12, 6), ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 0);
        Grid.SetColumn(toggle, 1);
        row.Children.Add(text);
        row.Children.Add(toggle);
        return row;
    }

    private static void Show(FrameworkElement anchor, Flyout flyout)
    {
        PopupOpen = true;
        flyout.Closed += (_, _) => PopupOpen = false;
        flyout.ShowAt(anchor);
    }
}