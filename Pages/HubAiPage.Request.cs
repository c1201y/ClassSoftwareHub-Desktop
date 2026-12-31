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
    private async Task SendAsync()
    {
        var text = HubAiInput.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;

        // ⚠️ 看历史时留下的那条「本次对话共 N tokens」页脚要清掉 ——
        //    它属于上一段对话，留在顶部会跟新消息混在一起（2026-10-20 截图里就顶在最上面）。
        foreach (var stale in HubAiMessages.Children.OfType<TextBlock>()
                     .Where(t => t.Tag as string == HistoryFooterTag).ToList())
        {
            HubAiMessages.Children.Remove(stale);
        }

        var model = AiModelStore.Active;
        if (model is null)
        {
            AddNotice("尚未添加模型。请到「设置 → Hub AI → 模型服务」添加一个。");
            return;
        }

        // 密钥可能根本不存在（旧版本允许留空就保存），Load 会抛 —— 先兜住再判
        var secret = "";
        try { secret = SecretStore.Load(model.EffectiveSecretId); }
        catch { secret = ""; }

        var cfg = model.ToConfig(secret);

        if (!cfg.IsUsable)
        {
            AddNotice("当前模型的配置不完整。请到「设置 → Hub AI → 模型服务」填写服务地址与模型名称。");
            return;
        }

        if (secret.Length == 0 && model.ProviderId != "local")
        {
            AddNotice($"「{model.Name}」还没有配置 API Key，暂时无法对话。请到「设置 → Hub AI → 模型服务」补上密钥。");
            return;
        }

        // 同一条会话同时只允许一条流。`HubAiRuntime.Start` 也会挡，但那是不声不响地 return，
        // 页面这边就会一直停在"生成中"（插进去的用户气泡永远等不到回答）。
        if (_runtime.IsRunning)
        {
            AddNotice("这一条还在生成中，请等它结束，或先点停止。");
            return;
        }

        // ⭐ 2026-10-23：编辑重发不再"截断重写"，而是**新开一支**。
        //    旧的提问和它的回答原样留在存档里，界面上用 ‹1/2› 切回来。
        if (_editingFromHistory)
        {
            _editingFromHistory = false;
            if (_editSource is not null) ForkForEdit(_editSource);
            _editSource = null;
        }

        var forkParentId = _forkParentId;      // 这一轮产生的新节点挂到谁下面
        var appendUser = _forkAppendUser;

        if (_forkPending)
        {
            _forkPending = false;
            _forkAppendUser = true;
            _forkParentId = null;

            // 上下文截到分叉点：旧分支的内容不能带进这一轮，否则模型会同时看到"两条并行的问题"
            var prefix = _forkKeep <= 0
                ? new List<SessionEntry>()
                : _branch.Take(_forkKeep).ToList();

            _runtime.Chat.Restore(prefix.Select(ToMessage));
        }

        HubAiInput.Text = string.Empty;
        SetBusy(true);
        _lastUserText = text;

        // 重新生成时不补提问气泡 —— 那一条本来就在界面上
        if (appendUser) HubAiMessages.Children.Add(MakeBubble(text, alignRight: true));

        // 一旦开始对话，欢迎屏收起来、本机状态露出来（2026-10-20：本机状况等聊过再显示）
        WelcomePanel.Visibility = Visibility.Collapsed;
        SidePanel.Visibility = Visibility.Visible;

        // 这一轮的气泡：运行时有变化就往它里面刷（切走再回来也能接上）
        var bubble = NewAssistantBubble();
        _liveBubble = bubble;

        // ⚠️ 先把"这条消息属于哪个运行时、哪一段存档"钉住（2026-10-23 修）：
        //    下面采集本机概况是 await 的，几百毫秒里用户完全可能已经切到别的会话；
        //    等回来再读页面上的 `_runtime` / `_currentSessionId`，消息就启动到别人身上了。
        var rt = _runtime;
        var sessionId = _currentSessionId;

        var snapshot = _snapshot ?? await MachineProbe.CollectAsync();
        _snapshot = snapshot;

        // 记下"这一轮开始前上下文有多少条"：收尾时多出来的部分才是这一轮新产生的节点
        var before = rt.Chat.Snapshot().Count;

        // ⛔⛔ 2026-10-23（方案 B）：不 await、不等结果 —— 交给运行时在后台跑。
        //    页面切走 / 切会话都不影响它跑完；回来重新订阅 Changed 就能看到实时内容。
        rt.Start(
            cfg,
            snapshot,
            LoadTools(),
            text,
            onCompleted: doneUsage => OnUi(() => FinishRun(rt, sessionId, forkParentId, before, bubble, doneUsage)),
            onFailed: ex => OnUi(() => FailRun(rt, sessionId, forkParentId, before, bubble, ex)),
            appendUserMessage: appendUser,
            approveTool: ApproveToolAsync);
    }

    /// <summary>
    /// 一轮问答收尾（成功 / 用户停止都走这里）。
    /// ⚠️ 单独抽出来是因为 `HubAiRuntime.Start` 是**不等待**的：原来的 try/finally 结构不再成立，
    ///    收尾动作得由回调来触发。
    /// <para>
    /// ⚠️ `rt` / `sessionId` / `bubble` 都是**发起时**钉住的，⛔ 不能改成读页面字段
    ///    （2026-10-23 修）：这一轮可能在后台跑完，那时用户早就切走了，
    ///    读 `_runtime` / `_currentSessionId` 会把结果存进别的会话、还会往别人的气泡上写。
    /// </para>
    /// </summary>
    /// <param name="forkParentId">这一轮的新节点要挂到哪个父节点下（null = 从根起，即新开一支）。</param>
    /// <param name="before">这一轮开始前上下文里的消息条数 —— 之后多出来的才是新产生的节点。</param>
    /// <param name="emptyText">一个 token 都没收到时写进气泡的占位文字；失败路径传 null（错误信息已经写上）。</param>
    private void FinishRun(HubAiRuntime rt, string? sessionId, string? forkParentId, int before,
                           Bubble? bubble, AiUsage usage, string? emptyText = "（已停止）")
    {
        // 只有页面还停在这条运行时上，才允许动界面
        var onScreen = ReferenceEquals(rt, _runtime);

        if (onScreen)
        {
            ShowStatus(null);
            RenderSoftwareHits();
            RenderActions(rt);
            SetBusy(false);
        }

        var body = rt.LiveBody;

        if (onScreen && bubble is not null)
        {
            // 一个 token 都没收到就结束了：把"已停止"写在气泡里，别留个空胶囊
            if (string.IsNullOrWhiteSpace(body))
            {
                if (emptyText is not null) MarkdownText.Apply(bubble.Body, emptyText, bubble.BodyForeground);
            }
            else
            {
                // ⚠️ 最后那一小段增量可能被 PaintLive 的 80ms 节流吃掉 —— 收尾补一次全量重绘
                MarkdownText.Apply(bubble.Body, body, bubble.BodyForeground);
            }

            bubble.Box.Visibility = Visibility.Visible;
            FinishBubble(bubble, usage, body);

            if (ReferenceEquals(_liveBubble, bubble)) _liveBubble = null;
        }

        PersistSession(rt, sessionId, forkParentId, before, usage);
    }

    /// <summary>请求失败：先把错误写清楚，再走统一的收尾（存档它已经生成的半截内容）。</summary>
    private void FailRun(HubAiRuntime rt, string? sessionId, string? forkParentId, int before,
                         Bubble bubble, Exception ex)
    {
        AppLog.Exception("hubai", ex, "对话请求");

        var onScreen = ReferenceEquals(rt, _runtime);

        if (onScreen)
        {
            AddNotice("请求失败：" + ex.Message);

            // 一个字都没生成出来 → 把错误顶在气泡里，否则那个气泡是空的
            if (string.IsNullOrWhiteSpace(rt.LiveBody))
                MarkdownText.Apply(bubble.Body, ex.Message, bubble.BodyForeground);
        }

        FinishRun(rt, sessionId, forkParentId, before, bubble, AiUsage.Empty, emptyText: null);
    }

    /// <summary>启用的工具。总闸关着、或工具包没装，都返回空 —— 模型于是只能看着体检单回答。</summary>
    /// <summary>
    /// 这次对话能用哪些工具 —— 判定只有一处（<see cref="ActiveTools.Load"/>）。
    /// ⚠️ 2026-10-30：浮层入口多了三个，两边各写一份会「页面有工具、浮层没有」。
    /// </summary>
    private static IReadOnlyList<ToolDefinition> LoadTools() => ActiveTools.Load();

    /// <summary>当前是否已经有一个授权框在等（同一时刻只允许一个）。</summary>
    private bool _approvalOpen;

    /// <summary>
    /// 会改动系统的工具执行前的确认框（2026-10-23 加）。
    /// <para>
    /// ⛔ 默认动作是**拒绝**（<c>DefaultButton = Close</c>，Esc / 回车都不会误放行）。
    /// ⚠️ 运行时在后台线程回调，这里必须先切回 UI 线程再弹窗。
    /// </para>
    /// </summary>
    /// <returns>true = 用户允许。</returns>
    private Task<bool> ApproveToolAsync(string id, string arguments)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        OnUi(async () =>
        {
            if (_approvalOpen)
            {
                tcs.TrySetResult(false);
                return;
            }

            _approvalOpen = true;

            try
            {
                var detail = string.IsNullOrWhiteSpace(arguments) ? "（无参数）" : arguments.Trim();
                if (detail.Length > 400) detail = detail[..400] + "…";

                var content = new StackPanel { Spacing = 8 };

                content.Children.Add(new TextBlock
                {
                    Text = $"助手要执行「{id}」，这个操作会改动本机状态。",
                    TextWrapping = TextWrapping.Wrap,
                });

                content.Children.Add(new TextBlock
                {
                    Text = detail,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                    FontSize = 12,
                    Opacity = 0.75,
                    TextWrapping = TextWrapping.Wrap,
                });

                var dialog = new ContentDialog
                {
                    RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
                    XamlRoot = XamlRoot,
                    Title = "允许这次操作？",
                    Content = content,
                    PrimaryButtonText = "允许",
                    CloseButtonText = "拒绝",
                    DefaultButton = ContentDialogButton.Close,
                };

                var result = await dialog.ShowAsync();
                tcs.TrySetResult(result == ContentDialogResult.Primary);
            }
            catch (Exception ex)
            {
                AppLog.Exception("hubai", ex, "工具授权对话框");
                tcs.TrySetResult(false);
            }
            finally
            {
                _approvalOpen = false;
            }
        });

        return tcs.Task;
    }
}
