using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

/// <summary>
/// 磁盘空间可视化：squarified treemap（见 <see cref="TreemapLayout"/>）+ 逐层下钻。
///
/// <para>
/// 表2-2 重做（2026-12-13）参考图吧工具箱 CE 的「空间清理」：
/// <b>精华</b>是「面积代表人占用、右键就地处理、切换有过渡」；
/// <b>糟粕</b>是「只有色块、看不到准确数字、想处理还得自己去翻路径」。
/// 所以这一页变成 <b>左列表 + 右树图</b>：列表给准确数字与占比条（能读、能右键），
/// 树图给整体直觉（能一眼看出谁最大）。⛔ 不做「右键直接删文件夹」—— 教室机器上误删代价太大，
/// 删除交给资源管理器（有回收站、有系统确认）。
/// </para>
/// <para>
/// ⛔ 扫描一律在后台线程跑，并且**可取消** —— 全盘几十万文件，扫到一半又不想等了是很正常的操作。
/// ⛔ 树图上的方块最多画 90 个，其余并成「其他」：再多既点不中也刷不动。
/// </para>
/// <para>
/// ⭐ 下钻不再重新扫描（2026-11-08 改）：一次扫描就把整棵目录树数完留在内存里，
/// 点方块、点面包屑、返回上一级全是查树，0 读取。
/// </para>
/// </summary>
public sealed partial class DiskMapPage : Page
{
    /// <summary>一次最多画多少块（超过就并成「其他」）。</summary>
    private const int MaxTiles = 90;

    private CancellationTokenSource? _cts;
    private DiskNode? _root;        // 本次扫描的树根
    private DiskNode? _current;     // 当前停留的目录
    private List<DiskRow> _rows = new();
    private string _scanPath = "";
    private bool _initialized;

    /// <summary>上一次点击的项与时刻，用来吃掉双击的第二下（见 EntryList_ItemClick）。</summary>
    private string _lastClickPath = "";
    private DateTime _lastClickUtc;

    public DiskMapPage()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            FillDrives();
        };

        // 离开页面就把扫描停掉，别让后台线程继续啃硬盘
        Unloaded += (_, _) => _cts?.Cancel();
    }

    // ══════════════════════════════════════════════════════
    //  启动
    // ══════════════════════════════════════════════════════

    private void FillDrives()
    {
        var drives = DiskUsage.FixedDrives();
        if (drives.Count == 0)
        {
            StatusText.Text = "没有可扫描的磁盘。";
            return;
        }

        foreach (var drive in drives)
        {
            var total = drive.TotalSize > 0 ? DiskUsage.FormatBytes(drive.TotalSize) : "未知";
            var free = drive.AvailableFreeSpace > 0 ? DiskUsage.FormatBytes(drive.AvailableFreeSpace) : "未知";

            DriveBox.Items.Add(new ComboBoxItem
            {
                Content = $"{drive.Name.TrimEnd('\\')}　可用 {free} / 共 {total}",
                Tag = drive.RootDirectory.FullName,
            });
        }

        // 默认从**当前用户的目录**开始：一上来就扫整个 C:\ 要等很久，
        // 而绝大多数人想找的就是自己目录里的大文件
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var homeRoot = Path.GetPathRoot(home) ?? "";
        var index = 0;

        for (var i = 0; i < DriveBox.Items.Count; i++)
        {
            if (DriveBox.Items[i] is ComboBoxItem item
                && string.Equals(item.Tag as string, homeRoot, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        DriveBox.SelectedIndex = index;

        var start = Directory.Exists(home) ? home : drives[0].RootDirectory.FullName;
        _ = ScanAsync(start);
    }

    private void DriveBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        if (DriveBox.SelectedItem is not ComboBoxItem item || item.Tag is not string root) return;

        _ = ScanAsync(root);
    }

    // ══════════════════════════════════════════════════════
    //  扫描（只在这里读磁盘）
    // ══════════════════════════════════════════════════════

    private async Task ScanAsync(string path)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _scanPath = path;
        SetBusy(true);
        BusyRing.IsActive = true;
        ScanButton.Content = "取消";
        StatusText.Text = "正在统计…（大目录可能要十几秒）";
        EmptyText.Visibility = Visibility.Collapsed;
        MapCanvas.Children.Clear();
        CrumbBar.Children.Clear();
        EntryList.ItemsSource = null;
        _rows = new List<DiskRow>();

        try
        {
            var result = await DiskUsage.ScanAsync(path, token, (dir, bytes, files) =>
            {
                // 进度来自后台线程 ⇒ 回 UI 线程再改文字
                if (!DispatcherQueue.HasThreadAccess)
                {
                    DispatcherQueue.TryEnqueue(() => ShowProgress(dir, bytes, files));
                    return;
                }

                ShowProgress(dir, bytes, files);
            });

            if (token.IsCancellationRequested) return;

            _root = result.RootNode;
            if (_root is null)
            {
                StatusText.Text = "这个位置没有可统计的内容。";
                return;
            }

            _current = _root;
            UpdateCrumb();
            RenderNode(_root, result);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消。";
        }
        catch (Exception ex)
        {
            AppLog.Exception("diskmap", ex, "扫描目录占用");
            StatusText.Text = "读取这个位置失败：" + ex.Message;
            EmptyText.Text = "读取失败：可能没有访问权限。\r\n可以选择别的目录，或用管理员身份运行。";
            EmptyText.Visibility = Visibility.Visible;
        }
        finally
        {
            SetBusy(false);
            BusyRing.IsActive = false;
            ScanButton.Content = "重新扫描";
        }
    }

    /// <summary>扫描中的进度：当前正在数哪个目录、已经数到多少。</summary>
    private void ShowProgress(string dir, long bytes, int files)
    {
        BusyRing.IsActive = true;
        StatusText.Text = $"正在统计 {DiskUsage.FormatBytes(bytes)}（{files:N0} 个文件）　{Shorten(dir)}";
    }

    private static string Shorten(string path)
    {
        const int max = 64;
        if (path.Length <= max) return path;
        return "…" + path[^max..];
    }

    private void Scan_Click(object sender, RoutedEventArgs e)
    {
        // 扫描中再点一次 = 取消
        if (_cts is { IsCancellationRequested: false } && BusyRing.IsActive)
        {
            _cts.Cancel();
            StatusText.Text = "正在停止…";
            return;
        }

        if (_scanPath.Length > 0) _ = ScanAsync(_scanPath);
    }

    private async void Pick_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
            };

            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;

            _ = ScanAsync(folder.Path);
        }
        catch (Exception ex)
        {
            AppLog.Exception("diskmap", ex, "选择文件夹");
            StatusText.Text = "无法打开文件夹选择器。";
        }
    }

    // ══════════════════════════════════════════════════════
    //  容量条（当前这块盘满没满）
    // ══════════════════════════════════════════════════════

    private void UpdateCapacity(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                ClearCapacity();
                return;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                ClearCapacity();
                return;
            }

            var total = drive.TotalSize;
            var free = drive.AvailableFreeSpace;
            var used = total - free;

            CapacityProgress.Value = total > 0 ? used * 100.0 / total : 0;
            CapacityText.Text = $"已用 {DiskUsage.FormatBytes(used)} / 共 {DiskUsage.FormatBytes(total)}";
            CapacityFreeText.Text = $"可用 {DiskUsage.FormatBytes(free)}";
        }
        catch
        {
            // 网络位置、已拔出的盘符都会在这里抛，不是错误，静默清空即可
            ClearCapacity();
        }
    }

    private void ClearCapacity()
    {
        CapacityProgress.Value = 0;
        CapacityText.Text = "";
        CapacityFreeText.Text = "";
    }

    // ══════════════════════════════════════════════════════
    //  下钻（只查树，不读磁盘）
    // ══════════════════════════════════════════════════════

    /// <summary>进入下一层。数据已在树里，纯内存操作。</summary>
    private void NavigateTo(DiskNode node)
    {
        _current = node;
        _scanPath = node.FullPath;
        UpdateCrumb();
        RenderNode(node);
    }

    // ══════════════════════════════════════════════════════
    //  渲染
    // ══════════════════════════════════════════════════════

    /// <param name="scanned">刚扫描完时传结果（用来显示耗时与跳过数），下钻时传 null。</param>
    private void RenderNode(DiskNode node, DiskScanResult? scanned = null)
    {
        if (scanned is not null)
        {
            var skipped = scanned.SkippedDirectories > 0
                ? $"，{scanned.SkippedDirectories} 个目录无权限已跳过"
                : "";
            var cut = scanned.Truncated ? "，已达时间或数量上限，结果为部分目录" : "";

            StatusText.Text =
                $"{DiskUsage.FormatBytes(scanned.TotalBytes)}　·　{scanned.FileCount:N0} 个文件" +
                $"　·　{scanned.Elapsed.TotalSeconds:0.0} 秒{skipped}{cut}";
        }
        else
        {
            StatusText.Text =
                $"{DiskUsage.FormatBytes(node.Bytes)}　·　{node.FileCount:N0} 个文件　·　本次统计的结果，未重新读取";
        }

        // 目录项要能点进下一层，所以先按路径把节点对回来，避免每次都翻一遍 Children
        var byPath = new Dictionary<string, DiskNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in node.Children) byPath[child.FullPath] = child;

        _rows = DiskUsage.ToEntries(node).Select(entry => new DiskRow
        {
            Name = entry.Name,
            FullPath = entry.FullPath,
            Bytes = entry.Bytes,
            Glyph = entry.IsDirectory ? "\uE8B7" : "\uE8A5",
            SizeText = DiskUsage.FormatBytes(entry.Bytes),
            Percent = node.Bytes > 0 ? entry.Bytes * 100.0 / node.Bytes : 0,
            IsDirectory = entry.IsDirectory,

            // 「其他 N 个文件」这一行是合成的，路径就是当前目录，不能拿去 explorer /select
            CanReveal = !entry.IsDirectory
                        && !string.Equals(entry.FullPath, node.FullPath, StringComparison.OrdinalIgnoreCase),

            Node = entry.IsDirectory && byPath.TryGetValue(entry.FullPath, out var child) ? child : null,
        }).ToList();

        EntryList.ItemsSource = _rows;

        FolderTitle.Text = string.IsNullOrEmpty(node.Name)
            ? node.FullPath.TrimEnd('\\')
            : node.Name;
        FolderPath.Text = node.FullPath;
        UpdateCapacity(node.FullPath);

        if (_rows.Count == 0)
        {
            EmptyText.Text = "这个位置没有可统计的内容（空目录，或全部没有访问权限）。";
            EmptyText.Visibility = Visibility.Visible;
            MapCanvas.Children.Clear();
            return;
        }

        EmptyText.Visibility = Visibility.Collapsed;
        DrawTreemap();
    }

    private void DrawTreemap()
    {
        MapCanvas.Children.Clear();

        var width = MapCanvas.ActualWidth;
        var height = MapCanvas.ActualHeight;
        if (width < 20 || height < 20) return;
        if (_rows.Count == 0) return;

        // 超过 MaxTiles 就并成「其他」：再多既点不中也刷不动
        var items = _rows.ToList();
        var others = new List<DiskRow>();

        if (items.Count > MaxTiles)
        {
            others = items.Skip(MaxTiles - 1).ToList();
            items = items.Take(MaxTiles - 1).ToList();
        }

        var weights = items.Select(i => (double)i.Bytes).ToList();
        if (others.Count > 0)
            weights.Add(others.Sum(o => (double)o.Bytes));

        var tiles = TreemapLayout.Squarify(weights, 0, 0, width - 4, height - 4);

        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            if (tile.Width < 3 || tile.Height < 3) continue;

            var isOther = i == items.Count;
            var row = isOther ? null : items[i];

            MapCanvas.Children.Add(BuildTile(tile, row, isOther, others));
        }

        // 换层时整块淡入一次（图吧那边的「动画做得很好」就是这个意思，但别做成逐块飞入）
        FadeIn(MapCanvas);
    }

    private Border BuildTile(TreemapLayout.Tile tile, DiskRow? row, bool isOther, List<DiskRow> others)
    {
        var seed = row?.FullPath ?? "其他";
        var color = TileColor(Math.Abs(seed.GetHashCode()) % 360);

        var border = new Border
        {
            Width = Math.Max(2, tile.Width - 2),
            Height = Math.Max(2, tile.Height - 2),
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(color),
        };

        Canvas.SetLeft(border, tile.X + 1);
        Canvas.SetTop(border, tile.Y + 1);

        var name = isOther ? $"其他 {others.Count} 项" : row!.Name;
        var bytes = isOther ? others.Sum(o => o.Bytes) : row!.Bytes;

        // 方块太小就只上色，不塞文字（塞了也是被裁一半的残字）
        if (tile.Width > 62 && tile.Height > 30)
        {
            var panel = new StackPanel { Padding = new Thickness(7, 5, 7, 5), Spacing = 1 };

            panel.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
            });

            if (tile.Height > 46)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = DiskUsage.FormatBytes(bytes),
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 1,
                });
            }

            border.Child = panel;
        }

        ToolTipService.SetToolTip(border, isOther
            ? $"其余 {others.Count} 项，合计 {DiskUsage.FormatBytes(bytes)}"
            : $"{row!.FullPath}\r\n{DiskUsage.FormatBytes(bytes)}　{(row.IsDirectory ? "文件夹" : "文件")}" +
              (row.Node is not null ? "\r\n单击进入下一层" : ""));

        if (row?.Node is { } node)
        {
            border.PointerPressed += (_, args) =>
            {
                args.Handled = true;
                NavigateTo(node);
            };

            border.PointerEntered += (_, _) => border.Opacity = 0.82;
            border.PointerExited += (_, _) => border.Opacity = 1;
        }

        return border;
    }

    private static void FadeIn(UIElement target)
    {
        target.Opacity = 0;

        var anim = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(200),
            EnableDependentAnimation = true,
        };

        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    /// <summary>按色相给方块上色：同一目录下颜色各不相同，深浅统一，深色主题上也压得住。</summary>
    private static Color TileColor(int hue)
    {
        var h = hue % 360;
        const double s = 0.42;
        const double v = 0.62;

        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        var m = v - c;

        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };

        return Color.FromArgb(0xE6,
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    // ══════════════════════════════════════════════════════
    //  列表操作
    // ══════════════════════════════════════════════════════

    private void EntryList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not DiskRow row) return;

        // ⛔ 双击会连发两次 ItemClick：第一下已经进到下一层，第二下会落到新列表的**别的行**上，
        //    表现就是「一顿连穿两层」。同一行 400ms 内的重复点击直接吃掉。
        if (row.FullPath == _lastClickPath
            && (DateTime.UtcNow - _lastClickUtc).TotalMilliseconds < 400)
        {
            return;
        }

        _lastClickPath = row.FullPath;
        _lastClickUtc = DateTime.UtcNow;

        // 单击文件夹 = 进入下一层；单击文件 = 在资源管理器里定位到它
        if (row.Node is { } node)
        {
            NavigateTo(node);
            return;
        }

        if (row.CanReveal) RevealInExplorer(row.FullPath);
    }

    private void EntryList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null and not ListViewItem)
            element = VisualTreeHelper.GetParent(element);

        if (element is not ListViewItem { DataContext: DiskRow row }) return;

        var menu = new MenuFlyout();

        if (row.Node is { } node)
        {
            var enter = new MenuFlyoutItem { Text = "打开此文件夹" };
            enter.Click += (_, _) => NavigateTo(node);
            menu.Items.Add(enter);
        }

        var reveal = new MenuFlyoutItem { Text = "在资源管理器中打开" };
        reveal.Click += (_, _) => RevealInExplorer(row.FullPath);
        menu.Items.Add(reveal);

        var copy = new MenuFlyoutItem { Text = "复制路径" };
        copy.Click += (_, _) => CopyPath(row.FullPath);
        menu.Items.Add(copy);

        menu.ShowAt(EntryList, e.GetPosition(EntryList));
        e.Handled = true;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_current.FullPath}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLog.Exception("diskmap", ex, "打开当前文件夹");
        }
    }

    /// <summary>在资源管理器中打开并选中该项目（文件夹会打开父目录并选中它本身）。</summary>
    private void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLog.Exception("diskmap", ex, "在资源管理器中定位");
        }
    }

    private static void CopyPath(string path)
    {
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(path);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Exception("diskmap", ex, "复制路径");
        }
    }

    // ══════════════════════════════════════════════════════
    //  面包屑
    // ══════════════════════════════════════════════════════

    private void UpdateCrumb()
    {
        CrumbBar.Children.Clear();

        if (_scanPath.Length == 0) return;

        var root = Path.GetPathRoot(_scanPath) ?? _scanPath;
        var rest = _scanPath.Length > root.Length ? _scanPath[root.Length..] : "";
        var parts = rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        var accumulated = root;
        CrumbBar.Children.Add(CrumbButton(root.TrimEnd('\\'), root, parts.Length == 0));

        foreach (var part in parts)
        {
            accumulated = Path.Combine(accumulated, part);
            CrumbBar.Children.Add(Chevron());
            CrumbBar.Children.Add(CrumbButton(part, accumulated, part == parts[^1]));
        }
    }

    private Button CrumbButton(string text, string path, bool isCurrent)
    {
        var button = new Button
        {
            Content = new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                FontWeight = isCurrent
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal,
            },
            Padding = new Thickness(6, 2, 6, 2),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Tag = path,
        };

        if (!isCurrent)
        {
            button.Click += (sender, args) =>
            {
                if (((Button)sender).Tag is not string target) return;

                // 优先在已有树里找：上钻同样是 0 读取
                var node = _root is null ? null : DiskUsage.Find(_root, target);
                if (node is not null)
                {
                    NavigateTo(node);
                    return;
                }

                // 树里没有（扫描被截断、或中途换过根），只能真扫
                _ = ScanAsync(target);
            };
        }

        return button;
    }

    private static TextBlock Chevron() => new()
    {
        Text = "›",
        FontSize = 12.5,
        Opacity = 0.4,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 窗口尺寸变了要重画：树图是按像素铺的，不重排就会留白或溢出
        if (_rows.Count > 0 && !BusyRing.IsActive) DrawTreemap();
    }

    /// <summary>扫描期间把下钻入口挡住，避免在旧树与新结果之间来回跳。</summary>
    private void SetBusy(bool busy)
    {
        CrumbBar.IsHitTestVisible = !busy;
        MapCanvas.IsHitTestVisible = !busy;
        EntryList.IsHitTestVisible = !busy;
    }
}

/// <summary>
/// 左侧列表的一行。x:Bind 只读，所以不需要通知机制 —— 每次重建列表都是全新的对象。
/// </summary>
public sealed class DiskRow
{
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string SizeText { get; init; } = "";
    public long Bytes { get; init; }

    /// <summary>占当前目录总量的百分比（0–100），直接给占比条用。</summary>
    public double Percent { get; init; }

    public bool IsDirectory { get; init; }

    /// <summary>能不能拿路径去资源管理器里定位（「其他 N 个文件」这种合成行不行）。</summary>
    public bool CanReveal { get; init; }

    /// <summary>对应树里的节点；文件夹才有，文件为 <c>null</c>。</summary>
    public DiskNode? Node { get; init; }
}
