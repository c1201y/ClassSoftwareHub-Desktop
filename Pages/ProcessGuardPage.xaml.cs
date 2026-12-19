using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Data;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Pages;

/// <summary>
/// 「程序专杀」页（tag = <c>procguard</c>）。
///
/// 2026-12-13 转正：原「实验性功能」下唯一一项，验收通过后从
/// <c>ExperimentalFeatureCatalog</c> 移除、并入「系统工具」；<c>NavLayout</c> 经
/// <c>ToolCatalog</c> 自动把它挂到系统工具下，所以导航里不需要再单独登记。
///
/// 表2-4 重做 + UI 评审落地（2026-12-13）。设计规约（Nick 定，**全应用通用**）：
///   · 卡片里只放固定内容，操作与结果用**弹窗**；
///   · 分栏之间一条竖线分隔，不各自套卡片底。
/// 评审收敛：全页统一「设置行」（SettingsCard）区块语言；详情改原生设置行；
///   说明文字用次级语义色（保证对比度），破坏性操作用危险色并二次确认。
///
/// 与「白板专杀」是**两个独立功能**（Nick 2026-09-28 明确要求不合并）。
/// </summary>
public sealed partial class ProcessGuardPage : Page
{
    private ProcessGuardConfig _cfg = new();

    /// <summary>当前选中（右侧正显示其详情）的程序；与 ListView.SelectedItem 同步。</summary>
    private ProcessGuardRule? _selected;

    /// <summary>重建列表 / 程序化恢复选中时，挡住 SelectionChanged 的重复渲染。</summary>
    private bool _suppressSelection;

    /// <summary>构造期给 ToggleSwitch 设初值会触发 Toggled，那一刻 _cfg 还没铺好 —— 铺完初值再放行。</summary>
    private bool _ready;

    public ProcessGuardPage()
    {
        InitializeComponent();

        _cfg = ProcessGuardConfig.Load();
        EnableSwitch.IsOn = _cfg.Enabled;

        RefreshPrograms();
        UpdateHint();
        RenderDetail(null);

        _ready = true;
    }

    // ── 全局开关 ──────────────────────────────────────────────

    private void EnableSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _cfg.Enabled = EnableSwitch.IsOn;
        _cfg.Save();
        UpdateHint();
    }

    private void UpdateHint()
    {
        var armed = _cfg.Rules.Count(r => r.Enabled);
        var withTime = _cfg.Rules.Count(r => r.Enabled && r.Times.Count > 0);

        SwitchHint.Text = _cfg.Enabled
            ? (withTime == 0
                ? "已开启，但还没有可执行的时间点 —— 为程序添加时间点后才会自动结束。"
                : $"已开启：{withTime} 个程序已设时间点，将在每天到达对应时间点时检查。本程序未运行时不会生效。")
            : (armed > 0
                ? "已关闭。开启后，到达各程序设定的时间点将自动结束其后台进程。"
                : "已关闭。添加程序并设定时间点后，可在此开启自动执行。");
    }

    // ── 程序列表 ─────────────────────────────────────────────

    private void RefreshPrograms()
    {
        _suppressSelection = true;
        ProgramsList.ItemsSource = null;
        ProgramsList.ItemsSource = _cfg.Rules;
        _suppressSelection = false;

        if (_selected is not null && _cfg.Rules.Contains(_selected))
        {
            _suppressSelection = true;
            ProgramsList.SelectedItem = _selected;
            _suppressSelection = false;

            // 程序化恢复选中时 SelectionChanged 被挡住 —— 这里补渲染详情，
            // 否则「添加程序」后左侧高亮已选中、右侧却还是空态（2026-12-13 修）。
            RenderDetail(_selected);
        }
        else
        {
            _selected = null;
            RenderDetail(null);
        }
    }

    private void ProgramsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        RenderDetail(ProgramsList.SelectedItem as ProcessGuardRule);
    }

    // ── 右侧详情（统一为原生设置行） ─────────────────────────

    private void RenderDetail(ProcessGuardRule? rule)
    {
        _selected = rule;
        DetailHost.Children.Clear();

        var has = rule is not null;
        DetailEmpty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        DetailHost.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (rule is null) return;

        // 二级标题：进程名。放在 32 高的容器里居中，与左栏「程序列表」栏头同一条重心线。
        var head = new Grid { MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new TextBlock
        {
            Text = rule.ProcessName,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        DetailHost.Children.Add(head);

        // 启用此程序
        var enable = new ToggleSwitch { IsOn = rule.Enabled, OnContent = "", OffContent = "", MinWidth = 0 };
        enable.Toggled += (_, _) =>
        {
            rule.Enabled = enable.IsOn;
            _cfg.Save();
            RefreshPrograms();
            UpdateHint();
        };
        DetailHost.Children.Add(new SettingsCard { Header = "启用此程序", Content = enable });

        // 结束时间点（编辑走弹窗）
        var edit = new Button { Content = "编辑", FontSize = 12, Padding = new Thickness(12, 4, 12, 4) };
        edit.Click += (_, _) => _ = EditTimesAsync(rule);
        DetailHost.Children.Add(new SettingsCard
        {
            Header = "结束时间点",
            Description = SecondaryText(rule.Times.Count == 0 ? "尚未设定" : string.Join("、", rule.Times)),
            Content = edit
        });

        // 存在可见窗口时
        var skip = new ToggleSwitch
        {
            IsOn = rule.SkipWhenRunning,
            OnContent = "跳过",
            OffContent = "强制结束",
            MinWidth = 0
        };
        skip.Toggled += (_, _) =>
        {
            rule.SkipWhenRunning = skip.IsOn;
            _cfg.Save();
        };
        DetailHost.Children.Add(new SettingsCard
        {
            Header = "存在可见窗口时",
            Description = SecondaryText("跳过则等下一个时间点，强制结束则立即结束。"),
            Content = skip
        });

        // 删除此程序（危险操作：危险色 + 二次确认）
        var del = new Button { Content = "删除此程序", FontSize = 12, Padding = new Thickness(12, 4, 12, 4) };
        if (Res("SystemFillColorCriticalBrush") is { } crit) del.Foreground = crit;
        del.Click += (_, _) => _ = DeleteRuleAsync(rule);
        DetailHost.Children.Add(new SettingsCard
        {
            Header = "删除此程序",
            Description = SecondaryText("移除该程序的时间点等配置。"),
            Content = del
        });
    }

    private static TextBlock SecondaryText(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Res("TextFillColorSecondaryBrush")
    };

    private static Brush? Res(string key)
    {
        try
        {
            if (Application.Current.Resources.TryGetValue(key, out var v) && v is Brush b) return b;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ProcessGuardPage", "Pages/ProcessGuardPage.xaml.cs:204", __ex); }
        return null;
    }

    /// <summary>该规则最后一个已设时间点，用作下拉初值；一条都没有时退回 17:30。</summary>
    private static TimeSpan LastPickedTime(ProcessGuardRule rule)
    {
        if (rule.Times.Count > 0
            && TimeSpan.TryParseExact(rule.Times[^1], @"hh\:mm", null, out var t))
        {
            return t;
        }
        return new TimeSpan(17, 30, 0);
    }

    // ── 时间点编辑弹窗 ───────────────────────────────────────

    private async Task EditTimesAsync(ProcessGuardRule rule)
    {
        // 改动即时写入并保存，所以底部只给一个「关闭」：
        // 原先「完成 / 取消」双按钮会误导 —— 「完成」看着像提交、点下去其实什么都没加，
        // 「取消」也回滚不了已经加进去的时间点（2026-12-13 Nick 反馈）。
        var dialog = new ContentDialog
        {
            Title = "结束时间点",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CornerRadius = new CornerRadius(8)
        };

        var chipsHost = new StackPanel { Spacing = 4 };

        void RefreshChips()
        {
            chipsHost.Children.Clear();

            // 加小标题：原先第一行直接是「17:30」，看不出这堆是什么
            chipsHost.Children.Add(new TextBlock
            {
                Text = "已设时间点",
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 2),
                Foreground = Res("TextFillColorSecondaryBrush")
            });

            if (rule.Times.Count == 0)
            {
                chipsHost.Children.Add(new TextBlock
                {
                    Text = "尚未设定。",
                    FontSize = 13,
                    Foreground = Res("TextFillColorTertiaryBrush")
                });
                return;
            }

            foreach (var t in rule.Times.ToArray())
            {
                var row = new Grid { ColumnSpacing = 8, MinHeight = 32 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new TextBlock
                {
                    Text = t,
                    FontSize = 14,
                    MinWidth = 56,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var rm = new Button
                {
                    Content = "移除",
                    FontSize = 12,
                    Padding = new Thickness(10, 3, 10, 3),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(rm, 2);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(rm, $"移除时间点 {t}");
                rm.Click += (_, _) =>
                {
                    rule.Times.Remove(t);
                    _cfg.Save();
                    RefreshChips();
                    UpdateHint();
                };
                row.Children.Add(rm);
                chipsHost.Children.Add(row);
            }
        }
        RefreshChips();

        // 时 / 分下拉 + 唯一的动作按钮
        var hh = new ComboBox { Width = 92, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 24; i++) hh.Items.Add(i.ToString("D2"));
        var mm = new ComboBox { Width = 92, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 60; i += 5) mm.Items.Add(i.ToString("D2"));

        var init = LastPickedTime(rule);
        hh.SelectedIndex = Math.Clamp(init.Hours, 0, 23);
        mm.SelectedIndex = Math.Clamp(init.Minutes / 5, 0, 11);

        var add = new Button
        {
            Content = "添加时间点",
            FontSize = 12,
            Padding = new Thickness(14, 5, 14, 5),
            VerticalAlignment = VerticalAlignment.Center
        };
        try
        {
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var acc) && acc is Style s)
                add.Style = s;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ProcessGuardPage", "Pages/ProcessGuardPage.xaml.cs:321", __ex); }
        add.Click += (_, _) =>
        {
            var h = hh.SelectedItem as string ?? "00";
            var m = mm.SelectedItem as string ?? "00";
            var hhmm = h + ":" + m;
            if (rule.Times.Contains(hhmm)) return;
            rule.Times.Add(hhmm);
            rule.Times.Sort(StringComparer.Ordinal);
            _cfg.Save();
            RefreshChips();
            UpdateHint();
        };

        var pickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        pickRow.Children.Add(hh);
        pickRow.Children.Add(new TextBlock
        {
            Text = "：",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center
        });
        pickRow.Children.Add(mm);
        pickRow.Children.Add(add);

        var root = new StackPanel { Spacing = 12, MinWidth = 340 };
        root.Children.Add(chipsHost);
        root.Children.Add(new Border
        {
            Height = 1,
            Background = Res("DividerStrokeColorDefaultBrush"),
            Margin = new Thickness(0, 2, 0, 2)
        });
        root.Children.Add(pickRow);
        dialog.Content = new ScrollViewer
        {
            MaxHeight = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root
        };

        await dialog.ShowAsync();

        // 关闭后刷新详情里的「结束时间点」摘要
        if (ReferenceEquals(_selected, rule)) RenderDetail(rule);
    }

    // ── 删除确认弹窗 ─────────────────────────────────────────

    private async Task DeleteRuleAsync(ProcessGuardRule rule)
    {
        var dialog = new ContentDialog
        {
            Title = "删除此程序",
            Content = $"删除后，{rule.ProcessName} 的结束时间点等配置将一并移除。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CornerRadius = new CornerRadius(8)
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        _cfg.Rules.Remove(rule);
        _cfg.Save();
        _selected = null;
        RefreshPrograms();
        UpdateHint();
        RenderDetail(null);
    }

    // ── 添加程序 ─────────────────────────────────────────────

    private async void AddProgram_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "添加程序",
            PrimaryButtonText = "添加",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CornerRadius = new CornerRadius(8)
        };
        try
        {
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var acc) && acc is Style s)
                dialog.PrimaryButtonStyle = s;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ProcessGuardPage", "Pages/ProcessGuardPage.xaml.cs:414", __ex); }

        var root = new StackPanel { Spacing = 12 };

        // 从运行中的程序选择（已过滤系统与服务）
        var combo = new ComboBox
        {
            Header = "从运行中的程序选择",
            PlaceholderText = "（已过滤系统与服务）",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        foreach (var c in ProcessGuard.ScanCandidates())
            combo.Items.Add(new ComboBoxItem { Content = c.Display, Tag = c.Name });
        root.Children.Add(combo);

        // 手动输入
        var nameBox = new TextBox { Header = "或手动输入进程名", PlaceholderText = "例如 chrome" };
        root.Children.Add(nameBox);

        // 复用已有配置
        var reuse = new ComboBox
        {
            Header = "复用已有配置（可选）",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        reuse.Items.Add(new ComboBoxItem { Content = "不复制", Tag = "" });
        foreach (var r in _cfg.Rules)
            reuse.Items.Add(new ComboBoxItem { Content = r.ProcessName, Tag = r.ProcessName });
        reuse.SelectedIndex = 0;
        root.Children.Add(reuse);

        var errorText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res("SystemFillColorCriticalBrush"),
            Visibility = Visibility.Collapsed
        };
        root.Children.Add(errorText);

        dialog.Content = root;

        // 在对话框内校验，不合法就留窗并提示（不往页面卡片里塞结果）
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var name = ProcessGuardConfig.NormalizeName(nameBox.Text);
            if (name.Length == 0 && combo.SelectedItem is ComboBoxItem ci && ci.Tag is string t)
                name = ProcessGuardConfig.NormalizeName(t);

            if (name.Length == 0)
            {
                args.Cancel = true;
                errorText.Text = "请输入或选择一个进程名。";
                errorText.Visibility = Visibility.Visible;
                return;
            }

            if (_cfg.Rules.Exists(r => string.Equals(
                    ProcessGuardConfig.NormalizeName(r.ProcessName), name, StringComparison.OrdinalIgnoreCase)))
            {
                args.Cancel = true;
                errorText.Text = $"{name} 已在列表中。";
                errorText.Visibility = Visibility.Visible;
                return;
            }

            var rule = new ProcessGuardRule { ProcessName = name };

            if (reuse.SelectedItem is ComboBoxItem rc && rc.Tag is string tpl && tpl.Length > 0)
            {
                var src = _cfg.Rules.FirstOrDefault(r => string.Equals(
                    ProcessGuardConfig.NormalizeName(r.ProcessName), tpl, StringComparison.OrdinalIgnoreCase));
                if (src is not null)
                {
                    rule.SkipWhenRunning = src.SkipWhenRunning;
                    rule.Enabled = src.Enabled;
                    rule.Times = new List<string>(src.Times);
                }
            }

            _cfg.Rules.Add(rule);
            _cfg.Save();
            _selected = rule;
            RefreshPrograms();
            UpdateHint();
        };

        await dialog.ShowAsync();
    }

    // ── 当前命中程序（弹窗） ─────────────────────────────────

    private async void ShowHits_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "当前命中程序",
            PrimaryButtonText = "仅检测",
            SecondaryButtonText = "立即结束",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CornerRadius = new CornerRadius(8)
        };
        try
        {
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var acc) && acc is Style s)
                dialog.PrimaryButtonStyle = s;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ProcessGuardPage", "Pages/ProcessGuardPage.xaml.cs:524", __ex); }

        var listHost = new StackPanel { Spacing = 2 };
        var resultText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };

        var host = new StackPanel { Spacing = 8 };
        host.Children.Add(new ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = listHost
        });
        host.Children.Add(resultText);
        dialog.Content = host;

        void RefreshHits()
        {
            listHost.Children.Clear();
            var list = ProcessGuard.ScanAll(_cfg);
            if (list.Count == 0)
            {
                listHost.Children.Add(SecondaryText("当前未检测到列表中的进程。"));
                return;
            }

            foreach (var p in list)
            {
                listHost.Children.Add(new TextBlock
                {
                    Text = $"{p.Name}（PID {p.Pid}）—— " + (p.HasWindow
                        ? "存在可见窗口，正在使用 → 将跳过"
                        : "无可见窗口，后台驻留 → 将结束"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        RefreshHits();

        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;                 // 不关窗，就地刷新结果
            var r = ProcessGuard.RunOnce(_cfg, dryRun: true);
            RefreshHits();
            resultText.Text = Format(r, "仅检测");
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            var r = ProcessGuard.RunOnce(_cfg, dryRun: false);
            ProcessGuard.Log($"手动结束：{r.Summary}"
                + (r.KilledNames.Count > 0 ? " 结束=" + string.Join("、", r.KilledNames) : "")
                + (r.Errors.Count > 0 ? " 失败=" + string.Join("；", r.Errors) : ""));
            RefreshHits();
            resultText.Text = Format(r, "立即结束");
        };

        await dialog.ShowAsync();
    }

    private static string Format(ProcessGuard.GuardResult r, string title)
    {
        var sb = new StringBuilder();
        sb.Append(title).Append("：").Append(r.Summary);

        if (r.KilledNames.Count > 0)
            sb.Append('\n').Append(r.DryRun ? "可结束的进程：" : "已结束的进程：").Append(string.Join("、", r.KilledNames));
        if (r.SkippedNames.Count > 0)
            sb.Append('\n').Append("因存在可见窗口而跳过的：").Append(string.Join("、", r.SkippedNames));
        if (r.Errors.Count > 0)
            sb.Append('\n').Append("结束失败：").Append(string.Join("；", r.Errors));

        return sb.ToString();
    }
}
