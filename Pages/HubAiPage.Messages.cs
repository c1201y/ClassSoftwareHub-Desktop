using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Diagnostics;
using ClassSoftwareHub.Desktop.Services.HubAi;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace ClassSoftwareHub.Desktop.Pages;

public sealed partial class HubAiPage
{
    /// <summary>一个 AI 气泡的三块内容：思考过程（可折叠）、正文、外框。</summary>
    /// <summary>
    /// 一个 AI 回合（2026-10-19 改成 WorkBuddy 式纯文本流）。
    ///
    /// <para>
    /// ⚠️ AI 内容**不再用聊天气泡**（Nick：「AI 生成的信息，我们就不用那种聊天气泡的方式了」）——
    /// 没有底色、没有边框，直接铺在页面上；用户消息仍然保留气泡（右对齐），两类信息一眼分得开。
    /// </para>
    /// <para>
    /// 「已完成」= 一个回合的全程：第一段思考 → 调用工具 → 继续思考 → 出正文。
    /// 状态行默认收起，点开能看到每一步；每段「深度思考」还能再展开。
    /// </para>
    /// </summary>
    private sealed class Bubble
    {
        public Border Box = null!;
        public TextBlock Status = null!;      // 「思考中」/「已完成 3m26s」
        public StackPanel Steps = null!;      // 思考段 + 工具条目

        /// <summary>
        /// 正文容器。
        /// ⚠️ 2026-10-23 从 <see cref="RichTextBlock"/> 换成 <see cref="StackPanel"/> ——
        ///    表格要真的画成 Grid，而 RichTextBlock 里塞不进 Grid（表格只会挤成一行竖线）。
        /// </summary>
        public StackPanel Body = null!;

        /// <summary>正文颜色。StackPanel 没有 Foreground 可继承，渲染时要显式传下去。</summary>
        public Microsoft.UI.Xaml.Media.Brush BodyForeground = null!;

        public StackPanel MetaActions = null!;
        public TextBlock MetaText = null!;     // 末尾元数据行（模型 · token · 参考价）

        /// <summary>思考段的折叠小标题（2026-10-23 起不再用 Expander，见 MakeCollapsible）。</summary>
        public Button? ThinkToggle;
        public FontIcon? ThinkChevron;

        /// <summary>折叠块的标题文字（有工具调用时改成「深度思考 · N 次工具调用」）。</summary>
        public TextBlock? ThinkCaption;

        /// <summary>折叠块的内容容器：思考段落与工具调用行按发生顺序排。</summary>
        public StackPanel? ThinkBody;

        /// <summary>**当前这一段**思考的文字块（工具调用之后就换新的一段）。</summary>
        public TextBlock? ThinkText;

        /// <summary>这一回合调了几次工具。</summary>
        public int ToolSteps;

        public readonly StringBuilder ThinkBuffer = new();

        public readonly Stopwatch Clock = Stopwatch.StartNew();

        /// <summary>入场动画只播一次（首个 token 到达、气泡真正可见的那一刻）。</summary>
        public bool EnterPlayed;

        public bool IsEmpty => Body.Children.Count == 0 && ThinkBuffer.Length == 0;
    }

    /// <summary>动态气泡用的一套颜色。</summary>
    /// <remarks>
    /// ⛔⛔ **代码里取主题色一律走 <see cref="ThemeBrush"/>**，别查 <c>Application.Current.Resources</c>：
    /// 后者认的是**应用级**主题（跟着系统定死那个），而本应用的主题是设在 <c>MainWindow.RootGrid</c> 上的，
    /// 两者不一致时（应用浅色 + 系统深色）就会刷出反色的文字。
    /// </remarks>
    private (Brush Background, Brush Border, Brush Text, Brush SubText) BubblePalette()
        => (ThemeBrush.Get(this, "CardBackgroundFillColorDefault"),
            ThemeBrush.Get(this, "CardStrokeColorDefault"),
            ThemeBrush.Get(this, "TextFillColorPrimary"),
            ThemeBrush.Get(this, "TextFillColorSecondary"));

    /// <summary>
    /// 新建一个 AI 回合的外壳。
    /// ⚠️ 先 Collapsed：从建出来到第一个 token 之间是空的，直接显示会留下一块空白。
    /// </summary>
    private Bubble NewAssistantBubble()
    {
        var palette = BubblePalette();

        // ── 头部：图标 + 名字 + 状态行 ──
        var headIcon = new FontIcon
        {
            Glyph = "\uE8F2",
            FontSize = 14,
            Foreground = palette.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var nameText = new TextBlock
        {
            Text = "Hub AI",
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = palette.Text,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0),
        };

        var status = new TextBlock
        {
            Text = "思考中",
            FontSize = 12.5,
            Foreground = palette.SubText,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(headIcon);
        head.Children.Add(nameText);
        head.Children.Add(status);

        // ── 步骤区：深度思考（可展开）+ 工具条目 ──
        var steps = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };

        // ── 正文 ──
        // ⚠️ StackPanel 而不是 RichTextBlock：表格要真正的 Grid（见 MarkdownText 的 StackPanel 重载）。
        //    字号/行高/颜色在这里定，渲染时按参数传给每个文本块。
        var body = new StackPanel { Spacing = 0 };

        // ── 末尾元数据：模型 · token · 参考价 · 耗时，右側跟复制/重试图标 ──
        // ⚠️ 2026-10-19 从"左侧独立栏"改成"正文末尾"：WorkBuddy 就是把这一排放在正文下方
        //    （Nick 指出「人家是放在文本末尾的左边啊」）。
        var metaText = new TextBlock
        {
            FontSize = 14,
            Foreground = palette.SubText,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var metaActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // 2026-10-20：复制/重试**靠左**（跟 ChatGPT 那类一致，操作紧跟正文末尾），
        // 模型与用量文字靠右；图标与字号都放大一档，太小了点不着。
        var metaRow = new Grid { Margin = new Thickness(0, 10, 0, 0), ColumnSpacing = 12 };
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaRow.Children.Add(metaActions);
        Grid.SetColumn(metaText, 1);
        metaRow.Children.Add(metaText);

        var content = new StackPanel();
        content.Children.Add(head);
        content.Children.Add(steps);
        content.Children.Add(body);
        content.Children.Add(metaRow);

        var box = new Border
        {
            Child = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 4, 0, 12),
            Visibility = Visibility.Collapsed,
        };

        HubAiMessages.Children.Add(box);
        ScrollToBottom();

        return new Bubble
        {
            Box = box,
            Status = status,
            Steps = steps,
            Body = body,
            BodyForeground = palette.Text,
            MetaActions = metaActions,
            MetaText = metaText,
            ThinkText = null!,
        };
    }

    /// <summary>
    /// 一个回合收尾：状态行改成「已完成 Ns」、左列填上模型与用量、挂上复制/重试图标。
    /// ⚠️ 状态行可点 —— 点开能看到这一回合的思考与工具调用全过程。
    /// </summary>
    private void FinishBubble(Bubble bubble, AiUsage usage, string markdown)
    {
        var palette = BubblePalette();

        bubble.Status.Text = $"已完成 {bubble.Clock.Elapsed.TotalSeconds:0}s";
        bubble.Status.PointerPressed += (_, _) =>
        {
            bubble.Steps.Visibility = bubble.Steps.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        };
        ToolTipService.SetToolTip(bubble.Status, "展开或收起本回合的思考与工具调用");

        // 没有步骤内容就别留一个空行
        if (bubble.Steps.Children.Count == 0) bubble.Steps.Visibility = Visibility.Collapsed;

        var modelName = AiModelStore.Active?.Name ?? App.Settings.Current.HubAiModel;
        var cost = EstimateCost(usage);

        // ⚠️ 不要把「已完成 Ns」再写一遍 —— 上面那行状态里已经有了（截图里两处重复，很啰嗦）
        bubble.MetaText.Text =
            $"{modelName} · {usage.TotalTokens:N0} tokens" + (cost.Length > 0 ? $" · {cost}" : "");

        bubble.MetaActions.Children.Add(MakeIconButton("\uE8C8", "复制", palette.SubText, () => CopyText(markdown)));
        bubble.MetaActions.Children.Add(MakeIconButton("\uE72C", "重试", palette.SubText, RetryLast));
    }

    /// <summary>元数据行里的图标按钮（复制 / 重试）。⛔ 不用文字按钮 —— 会跟正文抢注意力。</summary>
    private Button MakeIconButton(string glyph, string tooltip, Brush foreground, Action onClick)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 16, Foreground = foreground },
            Padding = new Thickness(8, 6, 8, 6),
            Background = null,
            BorderThickness = new Thickness(0),
        };

        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) => onClick();

        return button;
    }

    /// <summary>本轮工具命中过的软件，渲染成可点的卡片，点进详情页。</summary>
    private void RenderSoftwareHits()
    {
        var hits = _runtime.Chat.Session.SoftwareHits;
        if (hits.Count == 0) return;

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = "相关软件",
            FontSize = 12,
            Opacity = 0.6,
        });

        foreach (var hit in hits)
        {
            var button = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 9, 12, 9),
                Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = hit.Name,
                            FontSize = 13,
                            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        },
                        new TextBlock
                        {
                            Text = hit.Tagline,
                            FontSize = 11.5,
                            Opacity = 0.7,
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                },
            };

            var id = hit.Id;
            button.Click += (_, _) => Frame.Navigate(typeof(DetailPage), id, NavTransitions.Enter(Frame, typeof(DetailPage)));
            panel.Children.Add(button);
        }

        HubAiMessages.Children.Add(panel);
        ScrollToBottom();
    }

    /// <summary>
    /// 回答末尾「可以直接点」的按钮（需求 27）：换主题当场生效，其余只把用户送到对应页面。
    /// <para>
    /// ⚠️ 读的是**这一轮运行时**的会话（<paramref name="rt"/>），不是页面上的字段 ——
    ///    这一轮可能在用户切走之后才收尾，两个值那时已经不一样了（同 <see cref="FinishRun"/> 的说明）。
    /// </para>
    /// </summary>
    private void RenderActions(HubAiRuntime rt)
    {
        var actions = rt.Chat.Session.Actions;
        if (actions.Count == 0) return;

        var panel = Controls.AiActionBar.Build(actions, Services.HubAi.AiActionRunner.Run);
        if (panel is null) return;

        HubAiMessages.Children.Add(panel);
        ScrollToBottom();
    }

    private void AddNotice(string text)
        => HubAiMessages.Children.Add(MakeBubble(text, alignRight: false));

    /// <summary>上一次提问的原文，「重试」用它重发。</summary>
    private string? _lastUserText;

    /// <summary>
    /// 回答下方的脚注：用的哪个模型、花了多少、以及复制 / 重试。
    /// ⚠️ 模型名要显示出来 —— 用户切过模型后，光看回答分不出是谁答的。
    /// </summary>
    /// <summary>复制到剪贴板。复制的是**原始 Markdown**，粘到别处还能保住格式。</summary>
    private static void CopyText(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Exception("hubai", ex, "复制回答");
        }
    }
}
