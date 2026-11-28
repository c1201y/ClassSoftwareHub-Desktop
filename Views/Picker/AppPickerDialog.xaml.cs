using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Views.Picker;

/// <summary>应用选择列表里的一行。图标后补、勾选双向绑定，所以要实现属性通知。</summary>
public sealed class ScannedAppItem : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _iconLoaded;
    private bool _isSelected;

    public ScannedAppItem(string name, string path, bool selected = false)
    {
        Name = name;
        Path = path;
        _isSelected = selected;
    }

    public string Name { get; }

    public string Path { get; }

    /// <summary>这一行有没有被勾上。搜索过滤只换 ItemsSource，对象本身带着状态，所以勾选不会丢。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    /// <summary>取一次就记住，重复出现在可视区域时不重复读图标。</summary>
    public void EnsureIcon()
    {
        if (_iconLoaded) return;
        _iconLoaded = true;

        Icon = AppIconService.Get(Path);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// 从扫描结果里挑选应用。单列列表、系统勾选框、行高与悬停全部交给 ListView（2026-11-28 重做）。
/// 已经在侧边栏里的应用进来就是勾上的，再点一次取消即可。
/// </summary>
public sealed partial class AppPickerDialog : ContentDialog
{
    private readonly List<ScannedAppItem> _all;

    public AppPickerDialog(IReadOnlyList<ScannedApp> apps, IReadOnlyCollection<string>? preselectedPaths = null)
    {
        InitializeComponent();

        // 按钮的圆角只能从这三个属性进（见 XAML 里那段说明）。
        PrimaryButtonStyle = (Style)Resources["DialogPrimaryButtonStyle"];
        SecondaryButtonStyle = (Style)Resources["DialogButtonStyle"];
        CloseButtonStyle = (Style)Resources["DialogButtonStyle"];

        var picked = new HashSet<string>(preselectedPaths ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        _all = apps.Select(a => new ScannedAppItem(a.Name, a.Path, picked.Contains(a.Path))).ToList();
        AppList.ItemsSource = _all;

        foreach (var item in _all)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ScannedAppItem.IsSelected)) UpdatePrimary();
            };

        UpdatePrimary();

        // 列表高度跟着窗口走：窗口越高一次看到越多，但永远给标题 / 搜索 / 提示 / 按钮留出位置。
        // ⚠️ XamlRoot.Size 是**物理像素**，要除以 RasterizationScale 才是布局用的 DIP ——
        //    之前直接拿它当 DIP 算，列表被放到五百多，底部三颗按钮整个被挤出窗口（2026-11-28 实测）。
        //    285 是"非列表部分"占高（标题 + 搜索 + 提示 + 按钮 + 内外边距），减完才是列表能用的高度。
        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            AppList.MaxHeight = Math.Clamp(available - 285, 240, 430);
        };

        // 图标靠 shell 取，先把像素在后台备好，行滚到眼前时只差一次贴图。
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var item in _all) AppIconService.Prewarm(item.Path);
        });
    }

    /// <summary>用户勾选的应用。</summary>
    public IReadOnlyList<ScannedApp> Selected =>
        _all.Where(i => i.IsSelected)
            .Select(i => new ScannedApp(i.Name, i.Path))
            .ToList();

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;

        var query = (sender.Text ?? "").Trim();
        var matched = query.Length == 0
            ? _all
            : _all.Where(i => i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();

        AppList.ItemsSource = matched;
        UpdatePrimary();
    }

    private void AppList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ScannedAppItem item) return;
        item.IsSelected = !item.IsSelected;
    }

    private void UpdatePrimary()
    {
        // 已经是「管理」语义：勾上就加，取消勾选就移除，所以按钮固定叫「确定」。
        PrimaryButtonText = "确定";
        IsPrimaryButtonEnabled = _all.Count > 0;

        var visible = (AppList.ItemsSource as ICollection<ScannedAppItem>)?.Count ?? _all.Count;
        HintText.Text = _all.Count == 0
            ? "没有扫描到应用。可以用「浏览其他文件」直接挑选程序。"
            : visible == _all.Count
                ? $"共 {_all.Count} 个应用。已添加的保持勾选，取消勾选即移除。"
                : $"匹配 {visible} 个，共 {_all.Count} 个。已添加的保持勾选。";
    }

    private void AppList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        if (args.Item is not ScannedAppItem item) return;

        item.EnsureIcon();
    }
}
