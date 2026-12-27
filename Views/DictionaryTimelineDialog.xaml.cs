using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>时间线上的一条记录（查询历史或收藏单词）。</summary>
public sealed class TimelineItem
{
    public string Word { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public string FolderLabel { get; init; } = "";
    public string TimeLabel => At.ToString("yyyy-MM-dd HH:mm");
    public string DayKey => At.ToString("yyyy-MM-dd");
}

/// <summary>按天分组的一组记录（SemanticZoom 缩小视图的单元）。</summary>
public sealed class TimelineGroup : List<TimelineItem>
{
    public string Header { get; }

    public TimelineGroup(string header, IEnumerable<TimelineItem> items) : base(items) => Header = header;
}

/// <summary>
/// 历史记录 / 收藏夹详情：按天分组，SemanticZoom 切换日期组、AnnotatedScrollBar 滑轨定位、
/// CalendarDatePicker 自选日期。点一条即带出该单词并关闭弹窗。
/// </summary>
public sealed partial class DictionaryTimelineDialog : ContentDialog
{
    private const double GroupHeaderHeight = 36;
    private const double RowHeight = 44;

    private readonly List<TimelineGroup> _groups = new();
    private readonly List<double> _offsets = new();

    /// <summary>用户点选的单词；为空表示未选。</summary>
    public string PickedWord { get; private set; } = "";

    public DictionaryTimelineDialog()
    {
        InitializeComponent();
    }

    public void Load(IEnumerable<TimelineItem> items, string title, string subtitle)
    {
        Title = title;
        SubtitleText.Text = subtitle;
        DatePicker.Date = null;

        _groups.Clear();
        _offsets.Clear();

        foreach (var group in items
                     .OrderByDescending(i => i.At)
                     .GroupBy(i => i.DayKey)
                     .Select(g => new TimelineGroup(g.Key, g)))
        {
            _offsets.Add(_offsets.Count == 0 ? 0 : _offsets[^1] + GroupHeaderHeight + _groups[^1].Count * RowHeight);
            _groups.Add(group);
        }

        var source = (CollectionViewSource)Resources["GroupsSource"];
        source.Source = _groups.Count > 0 ? _groups : null;
        Zoom.IsZoomedInViewActive = true;

        var labels = new List<AnnotatedScrollBarLabel>();
        for (var i = 0; i < _groups.Count; i++)
            labels.Add(new AnnotatedScrollBarLabel(_groups[i].Header, _offsets[i]));
        TimeBar.Labels = labels;
    }

    private void DetailList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TimelineItem item) return;
        PickedWord = item.Word;
        Hide();
    }

    private int GroupAt(double offset)
    {
        var index = 0;
        for (var i = 0; i < _offsets.Count; i++)
            if (offset >= _offsets[i]) index = i;
            else break;
        return index;
    }

    private void TimeBar_DetailLabelRequested(AnnotatedScrollBar sender,
        AnnotatedScrollBarDetailLabelRequestedEventArgs args)
    {
        var index = GroupAt(args.ScrollOffset);
        args.Content = index < _groups.Count ? _groups[index].Header : "";
    }

    private void TimeBar_Scrolling(AnnotatedScrollBar sender, AnnotatedScrollBarScrollingEventArgs args)
    {
        var index = GroupAt(args.ScrollOffset);
        if (index >= _groups.Count || _groups[index].Count == 0) return;
        Zoom.IsZoomedInViewActive = true;
        DetailList.ScrollIntoView(_groups[index][0], ScrollIntoViewAlignment.Leading);
    }

    private void DatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (args.NewDate is not { } date || _groups.Count == 0) return;

        var key = date.ToString("yyyy-MM-dd");
        // 精确命中最直接；否则落到不晚于所选日期的最近一天
        var index = _groups.FindIndex(g => string.Equals(g.Header, key, StringComparison.Ordinal));
        if (index < 0)
        {
            index = _groups.FindIndex(g => string.CompareOrdinal(g.Header, key) < 0);
            if (index < 0) index = 0;
        }

        Zoom.IsZoomedInViewActive = true;
        if (_groups[index].Count > 0)
            DetailList.ScrollIntoView(_groups[index][0], ScrollIntoViewAlignment.Leading);
    }
}
