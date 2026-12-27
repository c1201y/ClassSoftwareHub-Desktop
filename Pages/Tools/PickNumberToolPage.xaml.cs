using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using ClassSoftwareHub.Desktop.Data;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;   // FlyoutPlacementMode
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.UI;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

/// <summary>
/// 随机抽号（对齐网页版 tools/PickNumberTool.vue）：
/// 加密随机抽号（Fisher–Yates）+ 滚动动画 + 不重复记录（本地存档）+ 公平性自检（2 万次直方图 + 卡方）+ 随机分组。
/// 2026-09-27（Nick）：抽取对象可以是号码范围，也可以是导入的班级名单（Excel / txt）。
/// 2026-09-29（Nick）：名单要能预览、能就地改名、能导出回 Excel / txt —— 见 Views\RosterEditorDialog。
/// </summary>
public sealed partial class PickNumberToolPage : Page
{
    private const int RollTicks = 16;
    private const int FairTotal = 20000;

    private static readonly string[] GroupModeItems = { "按组数（分成 N 组）", "按人数（每组 N 人）" };

    private readonly DispatcherQueueTimer _rollTimer;
    private readonly List<int> _used = new();
    private List<int> _pending = new();
    private int _ticks;
    private bool _animationEnabled = true;
    private bool _ready;
    private bool _updating;   // 正在刷提示（里面会把 CountBox.Maximum 往下夹，可能连带夹到 Value，要忽略掉）

    // ── 名单模式（2026-09-27 Nick 提）──
    private readonly List<string> _roster = new();
    private readonly List<string> _usedNames = new();
    private List<string> _pendingNames = new();
    private string _rosterSource = "";   // 导入时的文件名，只用来显示
    private int _savedMode;              // 从存档读出来的模式，铺完控件才生效
    private string _groupText = "";      // 最近一次分组结果的纯文本（给「复制结果」用）
    private bool _lastNoRepeat;          // 用于识别「不重复」切换，作为分轮界限
    private PickNumberHistory _history = new();

    public PickNumberToolPage()
    {
        InitializeComponent();
        ApplySplit();
        BodyHost.SizeChanged += (_, _) => ApplySplit();
        PageScroll.SizeChanged += (_, _) => ApplySplit();
        // 整页单一原生 ScrollViewer，滚轮交给系统处理，不做转发

        _rollTimer = DispatcherQueue.CreateTimer();
        _rollTimer.Interval = TimeSpan.FromMilliseconds(65);
        _rollTimer.IsRepeating = true;
        _rollTimer.Tick += (_, _) => RollTick();

        // 离开页面把抽号滚动停掉
        Unloaded += (_, _) => _rollTimer.Stop();

        foreach (var item in GroupModeItems) GroupModeBox.Items.Add(item);
        GroupModeBox.SelectedIndex = 0;

        LoadConfig();
        _history = PickNumberHistory.Load();
        _history.EnsureCurrent(NoRepeat, "打开工具");
        _history.Save();

        // 抽取对象：两条 Checked 已经挂在 XAML 上（PoolMode_Changed），这里只按存档恢复选中。
        // ⚠️ IsChecked 不能在 XAML 里写 True —— 见 App.xaml 里 CshModeCardStyle 的注释。
        if (_savedMode == 1) ModeRosterRadio.IsChecked = true;
        else ModeRangeRadio.IsChecked = true;

        FromBox.ValueChanged += (_, _) => OnSettingChanged();
        ToBox.ValueChanged += (_, _) => OnSettingChanged();
        CountBox.ValueChanged += (_, _) => OnSettingChanged();
        NoRepeatBox.Checked += (_, _) => OnSettingChanged();
        NoRepeatBox.Unchecked += (_, _) => OnSettingChanged();

        _ready = true;
        SyncPoolMode();
        RefreshHints();

        // 功能：抽号 / 随机分组 —— 一次只面对一件事（两件事共用上面的抽取对象设置）
        TaskBar.SelectedItem = TaskDrawItem;
        SyncTask();

        // 分组方式一换，「组数」这个标题就得跟着换（按人数时它其实叫「每组人数」）
        GroupModeBox.SelectionChanged += (_, _) => SyncGroupModeHeader();
        SyncGroupModeHeader();
    }

    private void ApplySplit()
    {
        Core.ResponsiveSplit.Apply(
            BodyHost, SplitGrid, DisplayHost, SettingsScroll,
            DisplayRow, SettingsRow, DisplayCol, SettingsCol,
            wideSplitMinHeight: 420);

        // 宽窗时让内容撑满可视高度，底部居中主操作固定在屏幕底部（切换模式/设置不位移）
        var narrow = BodyHost.ActualWidth > 0 && BodyHost.ActualWidth < Core.ResponsiveSplit.SingleColumnBelow;
        OuterGrid.MinHeight = narrow || PageScroll.ViewportHeight <= 0
            ? 0
            : Math.Max(0, PageScroll.ViewportHeight - 80);
    }

    /// <summary>「按组数」/「按人数」切换时，同步设置卡片的标题与提示（标题在卡片上，不在 NumberBox 上）。</summary>
    private void SyncGroupModeHeader()
    {
        GroupValueCard.Header = GroupModeBox.SelectedIndex <= 0 ? "组数" : "每组人数";
        RefreshGroupRangeHint();
    }

    /// <summary>分组页那一行小字：说清"要分的到底是哪个池子、有多少人/号"。</summary>
    private void RefreshGroupRangeHint()
    {
        if (UseRoster)
        {
            var total = _roster.Count;
            GroupRangeHint.Text = total > 0
                ? $"抽取池：导入的名单，共 {total} 人。"
                : "抽取池：尚未导入名单，请在右侧导入。";
            return;
        }

        GroupRangeHint.Text = PoolSize > 0
            ? $"抽取池：{Lo} ~ {Hi}，共 {PoolSize} 个号码。"
            : "抽取池：请先在右侧填写有效的号码范围。";
    }

    /// <summary>把这个工具丢到工具浮窗里跑（浮窗和这一页共用同一个抽号存档）。</summary>
    private void OpenPalette_Click(object sender, RoutedEventArgs e)
        => Views.ToolPaletteWindow.ShowTool("pick-number");

    // ══════════ 功能切换：抽号 / 随机分组 ══════════
    private void TaskBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        => SyncTask();

    /// <summary>按「功能」切换左右两块视图。底部固定主操作始终留在同一位置，只换文案与动作。</summary>
    private void SyncTask()
    {
        var draw = (TaskBar.SelectedItem?.Tag as string) != "group";
        DrawView.Visibility = draw ? Visibility.Visible : Visibility.Collapsed;
        GroupView.Visibility = draw ? Visibility.Collapsed : Visibility.Visible;
        DrawSettingsPanel.Visibility = draw ? Visibility.Visible : Visibility.Collapsed;
        GroupSettingsPanel.Visibility = draw ? Visibility.Collapsed : Visibility.Visible;

        if (DrawButton.IsEnabled)
            DrawButton.Content = draw ? "开始抽号" : "开始分组";
    }

    /// <summary>底部固定主操作：按当前功能分派到抽号或分组。</summary>
    private void MainAction_Click(object sender, RoutedEventArgs e)
    {
        if ((TaskBar.SelectedItem?.Tag as string) == "group") Group_Click(sender, e);
        else Draw_Click(sender, e);
    }

    // ══════════ 抽取对象：号码范围 / 名单 ══════════
    private bool UseRoster => ModeRosterRadio.IsChecked == true;

    private void PoolMode_Changed(object sender, RoutedEventArgs e) => OnPoolModeChanged();

    private void OnPoolModeChanged()
    {
        if (!_ready) return;
        SyncPoolMode();
        SaveConfig();
        RefreshHints();
    }

    /// <summary>按当前模式收起 / 放出对应的设置卡。</summary>
    private void SyncPoolMode()
    {
        var roster = UseRoster;
        RangeCard.Visibility = roster ? Visibility.Collapsed : Visibility.Visible;
        RosterCard.Visibility = roster ? Visibility.Visible : Visibility.Collapsed;

        // 2026-09-29：勾选框挤在控制行里，文案只能短 —— "抽过的名字不再出现"这种补充说明挪到悬停提示
        ToolTipService.SetToolTip(NoRepeatBox, roster ? "抽过的名字不再出现" : "抽过的不再出现");
        RefreshRosterText();
    }

    /// <summary>名单相关按钮的可用性（名单为空时"查看 / 编辑""清空""导出"都没意义）。</summary>
    private void RefreshRosterText()
    {
        var has = _roster.Count > 0;
        ClearRosterButton.IsEnabled = has;
        OpenRosterButton.IsEnabled = has;
    }

    /// <summary>
    /// 打开「查看 / 编辑名单」弹窗，回来时把改动收下。
    ///
    /// 弹窗里是"当场改、当场删"的语义，所以这里只做两件事：把结果写回抽取池、把界面刷一遍。
    /// ⚠️ 名单变了要顺手清掉「抽号记录」—— 记录里存的是**旧名字**，
    ///    留着会让"不重复"认不出改名后的人（同一个人被再抽一次）。
    /// </summary>
    private async void OpenRoster_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        var dialog = new Views.RosterEditorDialog(_roster, _rosterSource) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();

        var updated = dialog.Result;
        var same = updated.Count == _roster.Count && !updated.Where((n, i) => n != _roster[i]).Any();
        if (same) return;

        _roster.Clear();
        _roster.AddRange(updated);
        _usedNames.Clear();

        SaveConfig();
        RefreshRosterText();
        RefreshHints();
        Toast.Text = $"名单已更新，共 {_roster.Count} 人（抽号记录已重置）。";
    }

    // ══════════ 设置 ══════════
    private int From => double.IsNaN(FromBox.Value) ? 0 : (int)Math.Floor(FromBox.Value);
    private int To => double.IsNaN(ToBox.Value) ? 0 : (int)Math.Floor(ToBox.Value);
    private int Lo => Math.Min(From, To);
    private int Hi => Math.Max(From, To);
    /// <summary>号码范围上限（跟浮窗版一致）。一万个号足够任何班级场景，再大就是误输入了。</summary>
    private const int MaxRange = 9999;

    /// <summary>
    /// 池子大小 —— **已经夹到合法区间**，所以任何调用点都拿不到一个荒谬的数。
    ///
    /// ⚠️ 为什么必须夹：原来这里直接写 `Hi - Lo + 1`。
    ///   · 极端输入下（如 To = 2000000000）这个减法会在 int 上溢出变负；
    ///   · 老师在数字框里粘一个 100000000，`Enumerable.Range(Lo, size).ToList()` 会立刻申请
    ///     数亿个 int（几 GB）→ 先是界面冻死，再大一点直接 OutOfMemoryException。
    /// 这里用 long 算再夹到 MaxRange，从根上保证"绝不分配巨型列表"。
    /// 至于"要告诉老师范围填太大了"，由 <see cref="TryUseRange"/> 负责，不靠这里静默夹取。
    /// </summary>
    private int PoolSize
    {
        get
        {
            var raw = (long)Hi - Lo + 1;
            if (raw <= 0) return 0;
            return (int)Math.Min(raw, MaxRange);
        }
    }

    /// <summary>范围是否合法可用；不合法时给出能直接显示给老师的原因。</summary>
    private bool TryUseRange(out int size, out string error)
    {
        var raw = (long)Hi - Lo + 1;
        if (raw <= 1)
        {
            size = 0;
            error = "请填写有效的号码范围（如 1 ~ 50）";
            return false;
        }

        if (raw > MaxRange)
        {
            size = 0;
            error = $"号码范围过大（{raw:N0} 个），本工具上限为 {MaxRange}。请检查起止数字是否输入有误。";
            return false;
        }

        size = (int)raw;
        error = "";
        return true;
    }

    private int WantCount => double.IsNaN(CountBox.Value) ? 1 : Math.Max(1, (int)Math.Floor(CountBox.Value));
    private bool NoRepeat => NoRepeatBox.IsChecked == true;

    private void OnSettingChanged()
    {
        if (!_ready || _updating) return;   // _updating：刷提示时改 Maximum 会夹取 Value，别让它再回头存一遍

        // 「不重复」开关切换就开新一轮：从重复切到不重复，单独算一轮不重复记录
        if (NoRepeat != _lastNoRepeat)
        {
            _lastNoRepeat = NoRepeat;
            _history.StartNext(NoRepeat, NoRepeat ? "切换为不重复" : "切换为重复");
            _history.Save();
        }

        SaveConfig();
        RefreshHints();
    }

    private int UsedInRange => _used.Where(n => n >= Lo && n <= Hi).Distinct().Count();

    private void RefreshHints()
    {
        _updating = true;
        try { RefreshHintsCore(); }
        finally { _updating = false; }
    }

    /// <summary>
    /// 提示 + 「抽取数量」的上限。
    ///
    /// ⚠️ 上限按当前池子走（与浮窗版 MiniPickNumber 同一套规则）：名单模式跟人数、号码模式跟号码范围 ——
    ///    名单只有 10 人时，框里就不该填得出 11。旧版这个框的 Maximum 在 XAML 里写死 50，
    ///    名单超过 50 人的班就一次抽不完（2026-10-05 顺带修掉）。
    /// ⚠️ 改 Maximum 会把超标的 Value 夹进来并触发 ValueChanged，由 <see cref="_updating"/> 挡掉，
    ///    免得被当成"用户改了设置"再存一遍。
    /// </summary>
    private void RefreshHintsCore()
    {
        CountBox.Maximum = Math.Max(1, UseRoster ? _roster.Count : PoolSize);

        if (UseRoster) { RefreshRosterHints(); return; }

        SummaryText.Text = $"本次设置：从 {Lo} ~ {Hi} 中抽取 {WantCount} 个号" + (NoRepeat ? "，抽过的不再出现" : "");

        // 参数行右侧那句状态 —— 就在起止框旁边，不用去别处找
        PoolStatusText.Text = PoolSize > 0 ? PoolStatus(PoolSize, UsedInRange, "个号") : "请填写有效的号码范围（如 1 ~ 50）";

        RefreshUsedSummary();
        RefreshGroupRangeHint();
    }

    private void RefreshRosterHints()
    {
        var total = _roster.Count;
        var used = _usedNames.Count;

        SummaryText.Text = $"本次设置：从名单中抽取 {WantCount} 人" + (NoRepeat ? "，抽过的不再出现" : "");
        PoolStatusText.Text = total == 0
            ? "名单是空的 · 可先单击「示例名单」看一份现成的"
            : PoolStatus(total, used, "人");

        RefreshUsedSummary();
        RefreshGroupRangeHint();
    }

    /// <summary>「已抽取」入口的说明：按轮汇总，点开弹窗看时间与明细。</summary>
    private void RefreshUsedSummary()
    {
        var rounds = _history.Rounds;
        var draws = rounds.Sum(r => r.Draws.Count);
        UsedText.Text = draws == 0
            ? "暂无记录 · 点击查看抽号记录"
            : $"共 {rounds.Count} 轮 · {draws} 次抽号 · 点击查看时间与明细";
    }

    /// <summary>
    /// 参数行右侧那句状态：池子多大、抽掉多少、还剩多少。
    /// 抽完时直接把"怎么重来"写在这儿 —— 用户看到"剩 0 个"的第一反应就是找按钮。
    /// </summary>
    private string PoolStatus(int size, int used, string unit)
    {
        if (!NoRepeat) return $"共 {size} {unit}";
        var remain = Math.Max(0, size - used);
        return remain == 0
            ? $"共 {size} {unit} · 已抽完，可在「已抽取」中重置记录开始新一轮"
            : $"共 {size} {unit} · 已抽 {used} · 剩 {remain}";
    }

    /// <summary>记录行只列前 12 个，剩下的用省略号 —— 五十几个名字铺满两行反而看不清。</summary>
    private static string Head(IEnumerable<string> items)
    {
        var list = items.ToList();
        var shown = string.Join("、", list.Take(12));
        return list.Count > 12 ? shown + $" 等 {list.Count} 个" : shown;
    }

    // ══════════ 抽号 ══════════
    private static int RandInt(int n) => n <= 1 ? 0 : RandomNumberGenerator.GetInt32(n);

    private List<int>? PickOnce(int k)
    {
        var size = PoolSize;
        if (size <= 0 || k > size) return null;

        List<int> available;
        if (NoRepeat)
        {
            var usedSet = new HashSet<int>(_used);
            available = Enumerable.Range(Lo, size).Where(n => !usedSet.Contains(n)).ToList();
            if (available.Count < k) return null;
        }
        else
        {
            available = Enumerable.Range(Lo, size).ToList();
        }

        for (var i = available.Count - 1; i > 0; i--)
        {
            var j = RandInt(i + 1);
            (available[i], available[j]) = (available[j], available[i]);
        }
        return available.Take(k).ToList();
    }

    private void Draw_Click(object sender, RoutedEventArgs e)
    {
        HideError();

        if (UseRoster) { DrawFromRoster(); return; }

        var k = WantCount;
        if (!TryUseRange(out var size, out var rangeError)) { ShowError(rangeError); return; }
        if (k > size) { ShowError($"单次最多抽取 {size} 个号"); return; }
        if (NoRepeat && UsedInRange + k > size)
        {
            ShowError("范围内号码不足，请在「已抽取」中重置记录开始新一轮");
            return;
        }

        var final = PickOnce(k);
        if (final is null) { ShowError("抽号失败，请检查范围与数量"); return; }

        _pending = final;
        _ticks = 0;
        if (!_animationEnabled) { FinishDraw(); return; }
        DrawButton.IsEnabled = false;
        DrawButton.Content = "抽号中";
        _rollTimer.Start();
    }

    private void DrawFromRoster()
    {
        var k = WantCount;
        var total = _roster.Count;
        if (total == 0) { ShowError("名单是空的，请单击右侧的「导入名单」；不清楚格式可先单击「示例名单」。"); return; }
        if (k > total) { ShowError($"名单共 {total} 人，单次最多抽取 {total} 个"); return; }

        List<string> available;
        if (NoRepeat)
        {
            var usedSet = new HashSet<string>(_usedNames, StringComparer.OrdinalIgnoreCase);
            available = _roster.Where(n => !usedSet.Contains(n)).ToList();
            if (available.Count < k)
            {
                ShowError("名单中未抽取的人数不足，请在「已抽取」中重置记录开始新一轮");
                return;
            }
        }
        else
        {
            available = _roster.ToList();
        }

        Shuffle(available);
        _pendingNames = available.Take(k).ToList();
        _ticks = 0;
        if (!_animationEnabled) { FinishDraw(); return; }
        DrawButton.IsEnabled = false;
        DrawButton.Content = "抽号中";
        _rollTimer.Start();
    }

    /// <summary>Fisher–Yates（和号码模式同一套洗牌，保证公平性一致）。</summary>
    private static void Shuffle<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = RandInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private void RollTick()
    {
        _ticks++;
        var roster = UseRoster;

        if (_ticks >= RollTicks)
        {
            _rollTimer.Stop();
            FinishDraw();
            return;
        }

        // 滚动中：号码模式刷随机号，名单模式刷随机名字
        if (roster)
        {
            var total = _roster.Count;
            ShowNames(Enumerable.Range(0, _pendingNames.Count).Select(_ => _roster[RandInt(total)]).ToList(), rolling: true);
        }
        else
        {
            ShowResult(Enumerable.Range(0, _pending.Count).Select(_ => Lo + RandInt(PoolSize)).ToList(), rolling: true);
        }
    }

    /// <summary>动画结束（或关闭动画时直接出结果）：落定结果、回写不重复记录与按轮历史。</summary>
    private void FinishDraw()
    {
        var roster = UseRoster;
        DrawButton.IsEnabled = true;
        DrawButton.Content = (TaskBar.SelectedItem?.Tag as string) == "group" ? "开始分组" : "开始抽号";

        if (roster) ShowNames(_pendingNames, rolling: false);
        else ShowResult(_pending, rolling: false);

        var values = roster ? string.Join("、", _pendingNames) : string.Join("、", _pending);
        var pool = roster
            ? $"名单（{_roster.Count} 人）"
            : $"{Lo} ~ {Hi}";
        _history.AddDraw(NoRepeat, "打开工具", pool, values, roster ? _pendingNames.Count : _pending.Count);
        _history.Save();

        if (NoRepeat)
        {
            if (roster) _usedNames.AddRange(_pendingNames);
            else _used.AddRange(_pending);
            SaveConfig();
            RefreshHints();
        }
        else
        {
            RefreshUsedSummary();
        }
    }

    private void Animation_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _animationEnabled = AnimationSwitch.IsOn;
        SaveConfig();
    }

    /// <summary>号码结果的基准字号（2026-10-02 结果区改成整页舞台后定的，抽出来的号是这一页的主角）。</summary>
    private const double NumberFontSize = 72;

    /// <summary>名字结果的基准字号：名字比号码长，收一档。</summary>
    private const double NameFontSize = 44;

    private void ShowResult(IReadOnlyList<int> numbers, bool rolling)
    {
        var texts = numbers.Select(n => n.ToString()).ToList();
        ShowTexts(texts, NumberFontSize, rolling);
    }

    private void ShowNames(IReadOnlyList<string> names, bool rolling)
    {
        ShowTexts(names.ToList(), NameFontSize, rolling);
    }

    /// <summary>
    /// 结果区渲染：先按这一批内容把卡片槽位铺好，再一格一个"单行自适应"文本框。
    /// </summary>
    private void ShowTexts(IReadOnlyList<string> texts, double fontSize, bool rolling)
    {
        ResultHost.Children.Clear();
        LayoutStage(texts, fontSize);
        foreach (var t in texts) ResultHost.Children.Add(FitBox(t, fontSize, rolling));
        ResultHint.Visibility = texts.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 结果卡片槽位的尺寸随这一批内容走。
    ///
    /// ⛔⛔ 别再写死 180×112（2026-10-05 群反馈的原始 bug）：那时名字那层还写死
    ///      FontSize=44 ＋ MaxWidth=156 ＋ 强制折行，44px 一个汉字约 44px 宽 ⇒ 156px 只放得下 3 个字，
    ///      于是「门捷列夫」四个字必然折两行、「学过石油的语文老师」折三行直接顶穿 112 的卡片被裁掉。
    ///      根子上是"框太小"，不是名单数据有问题。
    ///
    /// 现在：宽度按这一批最长的文本估出来（号码只占 0.56 个字宽、汉字占 1 个字宽），
    /// 再按结果数量限制到"一行放得下几个"的平均宽度；万一还是不够（超长名字／窄窗口），
    /// 交给 FitBox 里的 Viewbox 等比缩小兜底 —— 总之名字不折行、也不会被裁。
    /// </summary>
    private void LayoutStage(IReadOnlyList<string> texts, double fontSize)
    {
        if (texts.Count == 0) return;

        // 舞台实际可用宽度；首帧之前拿不到（ActualWidth=0），按左栏（约 3/5）的常见宽度估一个。
        var stage = ResultHost.ActualWidth > 0 ? ResultHost.ActualWidth : 640;

        // 一行最多摆几个：结果少的时候给每个留足地方，多了才收。
        var perRow = texts.Count switch
        {
            <= 1 => 1,
            <= 4 => 2,
            <= 6 => 3,
            _ => 4,
        };

        var want = texts.Max(t => EstimateWidth(t, fontSize)) + 20;   // 左右各留 10 的呼吸位
        var room = stage / perRow - 8;                                // 平均分到每格的宽度
        ResultHost.ItemWidth = Math.Max(180, Math.Min(want, room));

        // 高度只跟字号走：号码 72px 的行高约 105，加 Viewbox 上下各 6 的呼吸位约 117；
        // 名字 44px 用不到 112，就保持原来的卡片高度不变。
        ResultHost.ItemHeight = Math.Max(112, fontSize * 1.45 + 12);
    }

    /// <summary>
    /// 结果卡里的一格：文本始终单行，放不下就整体等比缩小。
    /// <c>StretchDirection=DownOnly</c> 是关键 —— 只要放得下就原尺寸显示，
    /// 免得同一批里短名字被放大、长名字被缩小，几格字号参差不齐。
    /// ⛔ 别改回 <c>TextWrapping="Wrap"</c>：名字一折行就会顶穿卡片高度被裁（2026-10-05 群反馈）。
    /// </summary>
    private static Viewbox FitBox(string text, double fontSize, bool rolling)
    {
        // Typography.NumeralAlignment=Tabular：等宽数字。
        // 抽号结果是在 Viewbox 里等比缩放的，字体默认比例字宽时 —— 号码 `1` 比 `8` 窄 ⇒ 连**缩放比例**都跟着变，
        // 滚动换号那几帧数字会忽大忽小、左右乱飘。开了 tnum 每个数字同宽，字号与位置全程稳定。
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Opacity = rolling ? 0.72 : 1,
            TextWrapping = TextWrapping.NoWrap,
            TextAlignment = TextAlignment.Center,
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

        return new Viewbox
        {
            Margin = new Thickness(10, 6, 10, 6),
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = tb,
        };
    }

    /// <summary>粗略估宽（单位：px）：ASCII 按 0.56 个字宽，其余（汉字等全角）按 1 个字宽。</summary>
    private static double EstimateWidth(string text, double fontSize)
    {
        var em = 0.0;
        foreach (var ch in text) em += ch <= 0x7F ? 0.56 : 1.0;
        return em * fontSize;
    }

    private void ResetUsed_Click(object sender, RoutedEventArgs e)
    {
        _used.Clear();
        _usedNames.Clear();
        // 重置记录就是每一轮的分界：结束上一轮，按当前「不重复」状态开新一轮
        _history.StartNext(NoRepeat, "重置记录");
        _history.Save();
        SaveConfig();
        RefreshHints();
        Toast.Text = "已重置记录，开始新一轮";
    }

    private async void OpenHistory_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Views.PickNumberHistoryDialog(() => ResetUsed_Click(this, new RoutedEventArgs()))
        {
            RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
        RefreshUsedSummary();
    }

    // ══════════ 公平性自检 ══════════
    /// <summary>
    /// 在本机实抽 2 万次，画一张分布直方图 + 卡方结论。
    ///
    /// 2026-09-29：从"设置栏里的折叠区"改成"链接 + 浮出面板"。
    /// 折叠区那一版实测会被挤到可视区下面（AutomationId 还在，但高度被裁成 1px）——
    /// 对一个从没看过说明书的用户来说，等于这个功能不存在。浮出面板贴在链接上弹，
    /// 点哪儿看哪儿，也不占设置栏的高度。
    /// </summary>
    private void FairCheck_Click(object sender, RoutedEventArgs e)
    {
        var size = PoolSize;
        if (size <= 1) { Toast.Text = "请先填写有效的号码范围"; return; }

        // 2026-12-06：不再分 10 格。号码数不能被 10 整除时（1-57 → 每格 5 或 6 个号），
        // 各格期望值天生不等，柱高看着就"有偏差"，而那是分组造成的、不是抽号造成的。
        // 改成逐号码统计：每个号一根柱，期望值统一 FairTotal / size，偏差才是真偏差。
        var counts = new int[size];
        for (var i = 0; i < FairTotal; i++)
            counts[RandInt(size)]++;

        var expect = FairTotal / (double)size;

        var chi = 0.0;
        var maxDev = 0.0;
        for (var i = 0; i < size; i++)
        {
            chi += Math.Pow(counts[i] - expect, 2) / expect;
            maxDev = Math.Max(maxDev, Math.Abs(counts[i] - expect) / expect);
        }

        var maxCount = counts.Max();
        var minCount = counts.Min();
        var normal = chi < ChiCritical(size - 1);

        // 柱高按「最高柱 = 78」归一，理论均值画一条横线做参照 —— 用户一眼就能看出各柱是否贴着它。
        var scale = 78.0 / Math.Max(1, maxCount);

        var chart = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
        for (var i = 0; i < size; i++)
            chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < size; i++)
        {
            var bar = new Rectangle
            {
                Height = Math.Max(2, counts[i] * scale),
                RadiusX = 2,
                RadiusY = 2,
                Margin = new Thickness(0.5, 0, 0.5, 0),
                Fill = AccentBrush(),
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            ToolTipService.SetToolTip(bar, $"{Lo + i} 号：{counts[i]} 次（理论 {expect:0}）");
            Grid.SetColumn(bar, i);
            chart.Children.Add(bar);
        }

        // 理论均值参照线：贴在柱状区里，虚线感靠一条 1px 细条，不抢柱子。
        var meanLine = new Rectangle
        {
            Height = 1,
            Margin = new Thickness(0, 0, 0, expect * scale),
            Fill = Res("TextFillColorSecondaryBrush"),
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
        };
        Grid.SetColumnSpan(meanLine, Math.Max(1, size));
        chart.Children.Add(meanLine);

        // 号码标签：57 根柱放不下 57 个标签，只标首尾与四分之一、中点几处，其余靠悬停提示。
        var labels = new Grid();
        for (var i = 0; i < size; i++)
            labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        foreach (var index in LabelIndexes(size))
        {
            var label = new TextBlock
            {
                Text = (Lo + index).ToString(),
                FontSize = 10,
                Opacity = 0.6,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false,
            };
            Grid.SetColumn(label, index);
            labels.Children.Add(label);
        }

        var chartHost = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Bottom };
        chartHost.Children.Add(chart);
        chartHost.Children.Add(labels);

        var note = new TextBlock
        {
            Text = $"实抽 {FairTotal:N0} 次，共 {size} 个号，每号理论 {expect:0} 次；" +
                   $"实际最少 {minCount} 次、最多 {maxCount} 次，最大偏差 {maxDev * 100:0.0}%。" +
                   (normal ? "分布正常。" : "本次分布略有偏差，可再次抽取。"),
            FontSize = 12,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
        };

        // 弹层宽度只能给一个确定值，且必须小于 FlyoutPresenter 的 MaxWidth（456）减去它的内边距，
        // 否则右侧会被裁掉 —— 2026-12-06 修：原来写 460，比上限还宽，文字与柱子尾巴都被吞了。
        // 所有子项摊到同一个宽度上（StackPanel 竖向排列默认横向拉伸），不再各自定宽。
        const double PopupWidth = 420;

        var panel = new StackPanel { Spacing = 10, Width = PopupWidth };
        panel.Children.Add(new TextBlock
        {
            Text = "在本机实抽 2 万次，逐个号码检验分布是否均匀。",
            FontSize = 12,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 4),
            Height = 142,
            Background = Res("ControlFillColorDefaultBrush"),
            Child = chartHost,
        });
        panel.Children.Add(note);

        new Flyout { Content = panel, Placement = FlyoutPlacementMode.Top }.ShowAt(FairLink);
    }

    /// <summary>
    /// 逐号码直方图上要标数字的位置：首、尾、中点，以及两个四分之一处。
    /// 57 根柱时只这 5 个标签不会重叠；号码少（≤ 12）时干脆全标。
    /// </summary>
    private static IEnumerable<int> LabelIndexes(int size)
    {
        if (size <= 12) return Enumerable.Range(0, size);

        return new[] { 0, size / 4, size / 2, size * 3 / 4, size - 1 }.Distinct();
    }

    // ══════════ 随机分组 ══════════
    /// <summary>
    /// 随机分组：号码池与名单池共用上面的抽取池设置。
    ///
    /// ⚠️ 分组**不受**「不重复」记录影响，也不消耗它 —— 每次单击都是对整池独立洗牌，
    ///    所以可以反复分组、没有次数限制。用户最常问的就是"能分几次"，这句话直接写在页面上了。
    /// </summary>
    private void Group_Click(object sender, RoutedEventArgs e)
    {
        Toast.Text = "";
        if (UseRoster) { GroupRoster(); return; }

        if (!TryUseRange(out var size, out var rangeError)) { Toast.Text = rangeError; return; }
        if (size < 2) { Toast.Text = "至少要 2 个号码才能分组。"; return; }

        var byGroups = GroupModeBox.SelectedIndex <= 0;
        var value = GroupValue;
        var nums = Enumerable.Range(Lo, size).ToList();
        Shuffle(nums);

        var groupCount = Math.Max(1, byGroups ? Math.Min(value, size) : (int)Math.Ceiling(size / (double)value));
        var groups = new List<List<string>>();
        for (var i = 0; i < groupCount; i++) groups.Add(new List<string>());
        for (var i = 0; i < nums.Count; i++) groups[i % groupCount].Add(nums[i].ToString());
        // 号是整数，得按数值排（直接按字符串排会把 "10" 排到 "9" 前面）
        foreach (var g in groups) g.Sort((a, b) => int.Parse(a).CompareTo(int.Parse(b)));

        RenderGroups(groups, "个号");
    }

    /// <summary>名单分组：把导入的名字随机分成 N 组（或每组 N 人）。组内按姓名排序，看起来才整齐。</summary>
    private void GroupRoster()
    {
        var total = _roster.Count;
        if (total == 0) { Toast.Text = "尚未导入名单，请单击「导入名单」。"; return; }
        if (total < 2) { Toast.Text = "名单里至少要有 2 个人才能分组。"; return; }

        var byGroups = GroupModeBox.SelectedIndex <= 0;
        var value = GroupValue;
        var names = _roster.ToList();
        Shuffle(names);

        var groupCount = Math.Max(1, byGroups ? Math.Min(value, total) : (int)Math.Ceiling(total / (double)value));

        var groups = new List<List<string>>();
        for (var g = 0; g < groupCount; g++)
        {
            // 轮流发牌：第 g 组拿 names[g]、names[g+groupCount]、…（与号码模式同一种发法）
            var members = new List<string>();
            for (var i = g; i < names.Count; i += groupCount) members.Add(names[i]);
            members.Sort(StringComparer.CurrentCulture);
            groups.Add(members);
        }

        RenderGroups(groups, "人");
    }

    /// <summary>「组数 / 每组人数」框里的那个数（夹到合法区间，免得在 double 上溢出）。</summary>
    private int GroupValue
        => double.IsNaN(GroupValueBox.Value) ? 1 : Math.Max(1, Math.Min(9999, (int)Math.Floor(GroupValueBox.Value)));

    /// <summary>
    /// 画分组结果，同时攒一份纯文本给「复制结果」——
    /// 分完组通常要发到班级群里，复制出来的就是「第 1 组（6 人）：张三、李四…」这种能直接粘贴的格式。
    /// </summary>
    private void RenderGroups(List<List<string>> groups, string unit)
    {
        GroupHint.Visibility = Visibility.Collapsed;
        GroupsHost.Children.Clear();

        var text = new System.Text.StringBuilder();
        var chipWidth = unit == "人" ? 92 : 46;

        for (var i = 0; i < groups.Count; i++)
        {
            var members = groups[i];
            text.Append($"第 {i + 1} 组（{members.Count} {unit}）：")
                .Append(string.Join("、", members))
                .Append('\n');

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            row.Children.Add(new TextBlock
            {
                Text = $"第 {i + 1} 组 · {members.Count} {unit}",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var chips = new VariableSizedWrapGrid
            {
                Orientation = Orientation.Horizontal,
                ItemWidth = chipWidth,
                ItemHeight = 30,
            };
            foreach (var m in members)
            {
                chips.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 2, 8, 2),
                    Background = Res("ControlFillColorSecondaryBrush"),
                    Child = new TextBlock
                    {
                        Text = m,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                });
            }
            Grid.SetColumn(chips, 1);
            row.Children.Add(chips);
            GroupsHost.Children.Add(row);
        }

        _groupText = text.ToString().TrimEnd();
        CopyGroupsButton.IsEnabled = groups.Count > 0;
        Toast.Text = $"已分成 {groups.Count} 组，可反复分组。";
    }

    /// <summary>把分组结果按「第 N 组（x 人）：a、b…」复制到剪贴板，方便直接发群里。</summary>
    private void CopyGroups_Click(object sender, RoutedEventArgs e)
    {
        if (_groupText.Length == 0) return;
        try
        {
            var dp = new DataPackage();
            dp.SetText(_groupText);
            Clipboard.SetContent(dp);
            Toast.Text = "已复制分组结果";
        }
        catch { Toast.Text = "复制失败"; }
    }

    // ══════════ 本地存档 + 小工具 ══════════
    // 存档类型挪到 Data\PickNumberConfig.cs —— 工具页与置顶浮窗共用一份，字段不会再各写各的

    private void LoadConfig()
    {
        var cfg = PickNumberConfig.Load();

        _animationEnabled = cfg.AnimationEnabled;
        AnimationSwitch.IsOn = _animationEnabled;
        FromBox.Value = cfg.From;
        ToBox.Value = cfg.To;
        CountBox.Value = cfg.Count;
        NoRepeatBox.IsChecked = cfg.NoRepeat;
        _lastNoRepeat = cfg.NoRepeat;
        _used.Clear();
        _used.AddRange(cfg.Used);

        _roster.Clear();
        _roster.AddRange(cfg.Roster ?? new List<string>());
        _usedNames.Clear();
        _usedNames.AddRange(cfg.UsedNames ?? new List<string>());
        _rosterSource = cfg.RosterSource ?? "";
        _savedMode = cfg.Mode;
    }

    private void SaveConfig()
    {
        // 两个界面（工具页 / 置顶浮窗）共用同一个存档类型，字段不会再各写各的
        new PickNumberConfig
        {
            From = From,
            To = To,
            Count = WantCount,
            NoRepeat = NoRepeat,
            Used = _used,
            Mode = UseRoster ? 1 : 0,
            Roster = _roster,
            UsedNames = _usedNames,
            RosterSource = _rosterSource,
            AnimationEnabled = _animationEnabled,
        }.Save();
    }

    // ══════════ 示例名单 ══════════
    //
    // 2026-09-29（Nick 提）：静态示例名单 —— 和「示例名单」对话框里那两张图、两份示例文件是同一批姓名。
    /// <summary>示例名单里的姓名（10 人）。与 Assets/roster 下的示例文件保持一致。</summary>
    private static readonly string[] SampleNames =
    {
        "张伟", "王伟", "王芳", "李伟", "王秀英", "李秀英", "李娜", "张秀英", "刘伟", "张敏",
    };

    private async void SampleRoster_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        var dialog = new Views.RosterSampleDialog(_roster.Count > 0) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();

        if (dialog.UseSampleRequested) UseSampleRoster();
    }

    /// <summary>把示例的 10 个姓名装进抽取池，并切到名单模式 —— 让用户立刻能试一次。</summary>
    private void UseSampleRoster()
    {
        _roster.Clear();
        _roster.AddRange(SampleNames);
        _usedNames.Clear();          // 名单换了，上一份名单的抽号记录就没意义了（与导入名单同一处理）
        _rosterSource = "示例名单";

        if (!UseRoster) ModeRosterRadio.IsChecked = true;

        SaveConfig();
        SyncPoolMode();
        RefreshHints();
        Toast.Text = $"已载入示例名单（{SampleNames.Length} 人）。可单击「开始抽号」，或切到「随机分组」试一次。";
    }

    // ══════════ 名单导入 / 清空 ══════════

    private async void ImportRoster_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            foreach (var ext in NameRoster.TextExts) picker.FileTypeFilter.Add(ext);
            foreach (var ext in NameRoster.ExcelExts) picker.FileTypeFilter.Add(ext);

            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var names = NameRoster.Read(file.Path);
            if (names.Count == 0)
            {
                ShowError("该文件中未读取到姓名。txt / csv 请每行一个（或用逗号分隔）；"
                          + "Excel 请将姓名放在同一列。需要对照可单击「示例名单」。");
                return;
            }

            _roster.Clear();
            _roster.AddRange(names);
            _usedNames.Clear();          // 名单换了，上一份名单的抽号记录就没意义了
            _rosterSource = file.Name;

            // 导完直接切到名单模式，省得再点一次
            if (!UseRoster) ModeRosterRadio.IsChecked = true;

            SaveConfig();
                SyncPoolMode();
            RefreshHints();
            Toast.Text = $"已导入 {names.Count} 个姓名。";
        }
        catch (Exception ex)
        {
            ShowError("读取名单失败：" + ex.Message);
        }
    }

    private void ClearRoster_Click(object sender, RoutedEventArgs e)
    {
        _roster.Clear();
        _usedNames.Clear();
        _rosterSource = "";
        SaveConfig();
        SyncPoolMode();
        RefreshHints();
        Toast.Text = "已清空名单";
    }

    private Brush Res(string key, Color? fallback = null) => Services.ThemeBrush.Get(this, key);

    /// <summary>
    /// 卡方 0.001 显著性的临界值（自由度 = 号码数 - 1）。
    ///
    /// <para>
    /// 用 Wilson–Hilferty 近似：χ²(p, df) ≈ df · (1 − 2/(9df) + zₚ·√(2/(9df)))³，
    /// 0.001 上分位 z = 3.0902。原先是按 10 格写死的一张表（df 最多到 10），
    /// 改成逐号码后 df 会到 56 甚至更大，表不够用，所以换成通用公式。
    /// </para>
    /// </summary>
    private static double ChiCritical(int df)
    {
        if (df <= 0) return double.PositiveInfinity;

        const double z = 3.0902;                 // 标准正态 0.999 分位
        var term = 1.0 - 2.0 / (9.0 * df) + z * Math.Sqrt(2.0 / (9.0 * df));
        return df * Math.Pow(term, 3);
    }

    private Brush AccentBrush() => Services.ThemeBrush.Get(this, "AccentFillColorDefaultBrush");

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void HideError() => ErrorText.Visibility = Visibility.Collapsed;
}
