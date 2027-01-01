using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using ClassSoftwareHub.Desktop.Views.Picker;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.Storage;
using Windows.UI;

namespace ClassSoftwareHub.Desktop.Pages;














public sealed partial class SidebarLibraryPage : Page
{
    
    private const double DragSlop = 4;

    
    private const double GapDip = 59;

    
    private const int TouchHoldMs = 400;

    
    private const double TouchSlop = 12;

    
    
    
    
    
    
    
    private const int TouchStillMs = 150;

    
    private const double StillSlop = 3;

    
    
    
    
    private const int TouchHoldMaxMs = 900;

    
    private const int GateTickMs = 60;

    
    private const int MorphMs = 190;

    
    private const int SwapMs = 250;

    
    private const int SlotMs = 180;

    
    private const int FlightMs = 240;

    
    
    
    
    
    private const int SettleMs = 190;

    
    
    
    
    
    private const double DipScale = 0.972;

    
    private const double DipAt = 0.38;

    
    private const double LiftScale = 1.035;

    
    private const double TileW = 96;
    private const double TileH = 56;

    
    private readonly List<string> _ids = new();

    
    
    private readonly List<FrameworkElement> _tiles = new();

    private string? _dragId;                
    private bool _dragFromPreview;          
    private bool _dragging;                 
    private uint _pointerId;
    private Point _pressInRoot;
    private FrameworkElement? _pressSource;
    private Border? _ghost;                 
    private Microsoft.UI.Composition.Visual? _ghostVisual;  
    private Border? _ghostRing;             
    private double _dropDip = DipScale;     
    private Border? _hole;                  
    private Border? _pad;                   
    private FrameworkElement? _hiddenRow;   
    private int _holeSlot = -1;             
    private int _dragSrcIndex = -1;         
    private double _rowsTop;                
    private bool _swapping;                 
    
    
    

    
    
    
    
    
    private double _pageScrollOffset;       
    private double _maxMove;                

    
    
    
    
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _settleTimer;

    

    private bool _isTouch;                  
    private bool _armed;                    
    private bool _ending;                   
    private bool _latchScroll;              
    private Pointer? _heldPointer;          
    private DispatcherQueueTimer? _holdTimer;
    private DateTime _downAt;               
    private DateTime _lastMoveAt;           

    

    private double _srcW, _srcH;            
    private Point _grabRatio;               
    private Point _pointerInLayer;          
    private FrameworkElement? _ghostCard;   
    private FrameworkElement? _ghostTile;   
    private bool _ghostTileMode;            
    private bool _flying;                   
    private bool _ghostFrameHooked;         

    public SidebarLibraryPage()
    {
        InitializeComponent();

        
        
        Core.WheelRelay.Attach(this, PageScroll);

        LoadFromSettings();

        
        
        
        WorkspaceRoot.AddHandler(PointerMovedEvent, new PointerEventHandler(OnRootPointerMoved), true);

        
        
        WorkspaceRoot.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnRootPointerReleased), true);
        WorkspaceRoot.AddHandler(PointerPressedEvent, new PointerEventHandler(OnRootPointerPressed), true);

        
        
        
        Loaded += (_, _) =>
        {
            Services.ThemeBrush.Probe(this, "SidebarLibraryPage.Loaded");
            Refresh();
            SettleScrollToTop();
        };
        ActualThemeChanged += (_, _) => Refresh();

        
        Unloaded += (_, _) =>
        {
            // 卸载时取消未完成的拖拽，不能依赖下一帧或下一次抬手来收尾。
            if (_settleTimer is { } settle) { settle.Stop(); settle.Tick -= OnSettleTick; }
            _settleTimer = null;
            if (_holdTimer is { } hold) { hold.Stop(); hold.Tick -= OnHoldTick; }
            _holdTimer = null;
            var source = _pressSource;
            var pointer = _heldPointer;
            if (_dragId != null || _armed) EndDrag();
            if (source != null && pointer != null) source.ReleasePointerCapture(pointer);
            ReleaseScrollLatch();
            HideGhost();
            _flying = false;
            _tweens.Clear();
            UnhookTweenFrame();
            StopTweenWatch();
            if (_tweenWatch != null) _tweenWatch.Tick -= OnTweenWatch;
            _tweenWatch = null;
        };
    }

    

    private void LoadFromSettings()
    {
        _ids.Clear();
        foreach (var id in App.Settings.Current.SidebarModuleIds ?? Array.Empty<string>())
        {
            
            if (SidebarModules.Find(id) is not null && !_ids.Contains(id)) _ids.Add(id);
        }
    }

    private void Save()
    {
        App.Settings.Current.SidebarModuleIds = _ids.ToArray();
        App.Settings.Save();
        ToolSidebarWindow.ApplyModules();      
    }

    private void Refresh()
    {
        _dropDip = DropDipScale(App.Settings.Current.SidebarDropAnim);

        BuildLibrary();
        BuildPreview();

        if (SidebarButton is not null)
            SidebarButton.Content = ToolSidebarWindow.IsSidebarVisible ? "隐藏侧边栏" : "显示侧边栏";
    }

    
    
    
    
    

    
    
    
    
    
    
    

    
    
    
    
    

    
    
    
    
    
    
    
    private void SettleScrollToTop()
    {
        _settleTimer ??= DispatcherQueue.CreateTimer();
        _settleTimer.Interval = TimeSpan.FromMilliseconds(220);
        _settleTimer.IsRepeating = false;
        _settleTimer.Tick -= OnSettleTick;
        _settleTimer.Tick += OnSettleTick;
        _settleTimer.Start();
    }

    private void OnSettleTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        PageScroll.ChangeView(null, 0, null, true);
    }

    private void AddToEnd(string id)
    {
        if (_ids.Contains(id)) return;
        _ids.Add(id);
        Save();
        Refresh();
    }

    

    
    
    
    
    
    
    
    
    
    private Brush Br(string shortName)
    {
        var key = shortName switch
        {
            "ModCardBg" => "CardBackgroundFillColorDefaultBrush",
            "ModCardStroke" => "CardStrokeColorDefaultBrush",
            "ModHoverBg" => "SubtleFillColorSecondaryBrush",
            "ModAccent" => "AccentFillColorDefaultBrush",
            "ModTextDim" => "TextFillColorSecondaryBrush",
            _ => "TextFillColorPrimaryBrush",
        };

        return Services.ThemeBrush.Get(this, key);
    }

    

    private bool Dark => ActualTheme == ElementTheme.Dark
        || (ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

    private static Color AccentColor() =>
        new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);





    /// <summary>加入一个快捷应用；已经在列表里则返回 false。</summary>

    /// <summary>保存并把改动同步到侧边栏与快捷键。</summary>

    /// <summary>
    /// 「添加应用」：先列出开始菜单与桌面上的应用供多选，也可以改成自己挑文件。
    /// 教室里装的东西五花八门，让用户自己找 exe 路径太费劲（2026-11-22）。
    /// </summary>











    

    private void BuildLibrary()
    {
        LibraryPanel.Children.Clear();

        Grid? row = null;
        var col = 0;
        foreach (var m in SidebarModules.All)
        {
            if (col == 0)
            {
                row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                LibraryPanel.Children.Add(row);
            }

            var card = BuildLibraryCard(m, _ids.Contains(m.Id));
            Grid.SetColumn(card, col);
            row!.Children.Add(card);
            col = col == 0 ? 1 : 0;
        }
    }

    
    private Border BuildLibraryCard(SidebarModule m, bool used)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = m.Name,
            FontSize = 14.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Br("ModText")
        });
        text.Children.Add(new TextBlock
        {
            Text = used ? "已在侧边栏中" : m.Hint,
            FontSize = 11.5,
            Opacity = 0.65,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Br("ModTextDim")
        });

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new FontIcon
        {
            Glyph = m.Glyph,
            FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var badge = new FontIcon
        {
            Glyph = used ? "\uE73E" : "\uE710",        
            FontSize = 13,
            Opacity = used ? 0.55 : 0.8,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(badge, 2);
        grid.Children.Add(badge);

        var card = new Border
        {
            Height = 72,
            Padding = new Thickness(14, 0, 14, 0),
            Background = Br("ModCardBg"),
            BorderBrush = Br("ModCardStroke"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Tag = m.Id,
            Opacity = used ? 0.5 : 1,
            Child = grid
        };
        ToolTipService.SetToolTip(card, used ? $"{m.Name}（已在侧边栏中）" : $"{m.Name}：单击加入侧边栏，亦可拖入右侧");

        if (used) return card;                          

        card.PointerEntered += (_, _) => card.BorderBrush = Br("ModAccent");
        card.PointerExited += (_, _) => card.BorderBrush = Br("ModCardStroke");
        card.PointerPressed += (s, e) => BeginPress(s, e, m.Id, false);
        card.PointerMoved += OnPointerMoved;
        card.PointerReleased += OnPointerReleased;
        card.PointerCaptureLost += (_, _) => CancelDrag();
        
        
        card.PointerCanceled += (_, _) => CancelDrag();
        return card;
    }

    

    private void BuildPreview()
    {
        PreviewPanel.Children.Clear();
        HoleLayer.Children.Clear();
        _tiles.Clear();
        _hole = null;
        _tweens.Clear();        
        UnhookTweenFrame();     
        StopTweenWatch();

        
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = "常用工具",
            FontSize = 10,
            Opacity = 0.55,
            Width = 96,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 2)
        });

        foreach (var id in _ids)
        {
            if (SidebarModules.Find(id) is { } m) PreviewPanel.Children.Add(BuildRow(m));
        }

        if (_ids.Count == 0)
        {
            PreviewPanel.Children.Add(new TextBlock
            {
                Text = "将左侧\n卡片拖入此处",
                FontSize = 10.5,
                Opacity = 0.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Width = 96,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(4, 10, 4, 10)
            });
        }

        
        
        _pad = new Border
        {
            Width = TileW,
            Height = 0,
            Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        PreviewPanel.Children.Add(_pad);

        
        _holeSlot = -1;
        _hiddenRow = null;
        _dragSrcIndex = -1;

        
    }

    
    
    
    
    
    
    
    
    private FrameworkElement BuildRow(SidebarModule m)
    {
        var index = _ids.IndexOf(m.Id);
        var tile = BuildTile(m);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(ActionButton("\uE70E", "上移一位", m.Id, MoveUp_Click, index > 0));
        actions.Children.Add(ActionButton("\uE70D", "下移一位", m.Id, MoveDown_Click, index < _ids.Count - 1));
        actions.Children.Add(ActionButton("\uE711", "从侧边栏移除", m.Id, Remove_Click, true));

        var row = new Grid { Height = TileH, ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(tile);
        Grid.SetColumn(actions, 1);
        row.Children.Add(actions);

        _tiles.Add(row);
        return row;
    }

    
    private Button ActionButton(string glyph, string tip, string id, RoutedEventHandler onClick, bool enabled)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 15 },
            Width = 38,
            Height = 38,
            MinWidth = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Tag = id,
            IsEnabled = enabled,
            Opacity = enabled ? 0.85 : 0.28
        };
        ToolTipService.SetToolTip(b, tip);
        b.PointerEntered += (_, _) => { if (enabled) b.Background = Br("ModHoverBg"); };
        b.PointerExited += (_, _) => b.Background = new SolidColorBrush(Colors.Transparent);
        b.Click += onClick;
        return b;
    }

    
    private Border BuildTile(SidebarModule m)
    {
        var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new FontIcon
        {
            Glyph = m.Glyph,
            FontSize = 19,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        content.Children.Add(new TextBlock
        {
            Text = m.ShortName,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Br("ModText")
        });

        var tile = new Border
        {
            Width = TileW,
            Height = TileH,
            CornerRadius = new CornerRadius(6),
            Background = Br("ModCardBg"),
            BorderBrush = Br("ModCardStroke"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 0, 4, 0),
            Tag = m.Id,
            Child = content
        };
        ToolTipService.SetToolTip(tile, $"{m.Name}：拖动可调整顺序，拖至别处松手即移除");

        tile.PointerEntered += (_, _) =>
        {
            tile.Background = Br("ModHoverBg");
            tile.BorderBrush = Br("ModAccent");
        };
        tile.PointerExited += (_, _) =>
        {
            tile.Background = Br("ModCardBg");
            tile.BorderBrush = Br("ModCardStroke");
        };
        tile.PointerPressed += (s, e) => BeginPress(s, e, m.Id, true);
        tile.PointerMoved += OnPointerMoved;
        tile.PointerReleased += OnPointerReleased;
        tile.PointerCaptureLost += (_, _) => CancelDrag();
        tile.PointerCanceled += (_, _) => CancelDrag();

        return tile;
    }


    

    
    private Point LayerPoint(FrameworkElement el)
    {
        try { return el.TransformToVisual(DragLayer).TransformPoint(new Point(0, 0)); }
        catch { return new Point(0, 0); }
    }

    
    private FrameworkElement? LibraryCardEl(string id)
    {
        foreach (var row in LibraryPanel.Children)
        {
            if (row is not Grid g) continue;
            foreach (var c in g.Children)
            {
                if (c is FrameworkElement fe && (fe.Tag as string) == id) return fe;
            }
        }
        return null;
    }

    
    
    
    
    private (double W, double H) CardSize()
    {
        foreach (var row in LibraryPanel.Children)
        {
            if (row is not Grid g) continue;
            foreach (var c in g.Children)
            {
                if (c is FrameworkElement fe && fe.ActualWidth > 1 && fe.ActualHeight > 1)
                    return (fe.ActualWidth, fe.ActualHeight);
            }
        }
        return (_srcW > 1 ? _srcW : 300, 72);
    }

    
    private bool IsOverLibrary(Point inRoot)
    {
        try
        {
            if (LibraryPanel.ActualWidth < 1 || LibraryPanel.ActualHeight < 1) return false;
            var p = LibraryPanel.TransformToVisual(WorkspaceRoot).TransformPoint(new Point(0, 0));
            return new Rect(p.X, p.Y, LibraryPanel.ActualWidth, LibraryPanel.ActualHeight).Contains(inRoot);
        }
        catch { return false; }
    }

    
    
    
    
    
    
    
    
    

    
    private int VisibleCount => _tiles.Count - (_dragSrcIndex >= 0 ? 1 : 0);

    
    private int VisibleIndex(int k) => _dragSrcIndex >= 0 && k > _dragSrcIndex ? k - 1 : k;

    
    
    
    
    
    private double RowOffset(int k) =>
        _holeSlot >= 0 && VisibleIndex(k) >= _holeSlot ? GapDip : 0;

    
    private void ApplyRowOffsets(bool animate)
    {
        for (var k = 0; k < _tiles.Count; k++)
        {
            if (k == _dragSrcIndex) continue;           
            SlideRow(_tiles[k], RowOffset(k), animate);
        }
    }

    
    
    
    
    
    private int SlotFromPointer(double yInPanel)
    {
        for (var v = 0; v < VisibleCount; v++)
        {
            if (yInPanel < _rowsTop + v * GapDip + TileH / 2) return v;
        }
        return VisibleCount;
    }

    
    private int InsertIndexFromSlot(int slot) =>
        slot + (_dragSrcIndex >= 0 && slot >= _dragSrcIndex ? 1 : 0);

    
    private void MeasureRowsTop()
    {
        _rowsTop = 0;
        if (PreviewPanel.Children.Count <= 1) return;
        if (PreviewPanel.Children[1] is not FrameworkElement first) return;
        _rowsTop = first.TransformToVisual(PreviewPanel).TransformPoint(new Point(0, 0)).Y;
    }

    
    
    
    
    private void UpdateHole(int slot)
    {
        if (slot == _holeSlot) return;
        _holeSlot = slot;
        Log($"空档 -> {slot}（可见 {VisibleCount} 行 / 整体 {_tiles.Count} 行）");

        ApplyRowOffsets(animate: true);
        AnimatePad();
        ShowHole();
    }

    
    private void ShowHole()
    {
        if (_holeSlot < 0)
        {
            if (_hole is not null) FadeElement(_hole, 0, 110);
            return;
        }

        if (_hole is null)
        {
            _hole = new Border
            {
                Width = TileW,
                Height = TileH,
                CornerRadius = new CornerRadius(6),
                Background = Br("ModHoverBg"),
                BorderBrush = Br("ModAccent"),
                BorderThickness = new Thickness(1),
                Opacity = 0
            };
            HoleLayer.Children.Add(_hole);
        }

        
        
        Canvas.SetLeft(_hole, 0);
        Canvas.SetTop(_hole, _rowsTop + _holeSlot * GapDip);
        FadeElement(_hole, 1, 110);
    }

    
    private void AnimatePad()
    {
        if (_pad is not { } pad) return;
        AnimateHeight(pad, _holeSlot >= 0 ? GapDip : 0, SlotMs);
    }

    
    
    
    
    
    
    
    
    
    

    private sealed class SlideTween
    {
        public FrameworkElement Owner = null!;
        public Action<double> Apply = _ => { };
        public double From;
        public double To;
        public int Ms;
        public long StartTs;                    
        public Action? Done;
    }

    private readonly List<SlideTween> _tweens = new();
    private bool _tweenFrameHooked;
    private long _lastTweenStepTs;      
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _tweenWatch;

    
    
    
    
    
    
    
    
    
    
    
    private static double RowShift(FrameworkElement row) => row.Margin.Top;

    private static void SetRowShift(FrameworkElement row, double v)
    {
        row.Margin = new Thickness(0, v, 0, -v);
    }

    
    private void SlideRow(FrameworkElement row, double to, bool animate)
    {
        if (!animate)
        {
            CancelTween(row);
            SetRowShift(row, to);
            return;
        }

        var from = RowShift(row);
        if (Math.Abs(from - to) < 0.5) return;

        StartTween(row, v => SetRowShift(row, v), from, to, SlotMs, done: null);
    }

    
    
    
    
    
    
    
    
    
    
    
    private void StartTween(FrameworkElement owner, Action<double> apply, double from, double to, int ms,
                            Action? done)
    {
        CancelTween(owner);
        _tweens.Add(new SlideTween
        {
            Owner = owner,
            Apply = apply,
            From = from,
            To = to,
            Ms = ms,
            StartTs = Stopwatch.GetTimestamp(),
            Done = done
        });
        HookTweenFrame();
        EnsureTweenWatch();
    }

    private void CancelTween(FrameworkElement owner)
    {
        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_tweens[i].Owner, owner)) _tweens.RemoveAt(i);
        }
    }

    private void HookTweenFrame()
    {
        if (_tweenFrameHooked) return;
        CompositionTarget.Rendering += OnTweenFrame;
        _tweenFrameHooked = true;
    }

    private void UnhookTweenFrame()
    {
        if (!_tweenFrameHooked) return;
        CompositionTarget.Rendering -= OnTweenFrame;
        _tweenFrameHooked = false;
    }

    private void OnTweenFrame(object? sender, object e) => StepTweens();

    
    
    
    
    
    
    
    
    private void EnsureTweenWatch()
    {
        _tweenWatch ??= DispatcherQueue.CreateTimer();
        _tweenWatch.Interval = TimeSpan.FromMilliseconds(250);
        _tweenWatch.IsRepeating = true;
        _tweenWatch.Tick -= OnTweenWatch;
        _tweenWatch.Tick += OnTweenWatch;
        if (!_tweenWatch.IsRunning) _tweenWatch.Start();
    }

    private void StopTweenWatch()
    {
        _tweenWatch?.Stop();
    }

    private void OnTweenWatch(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (_tweens.Count == 0) { StopTweenWatch(); return; }

        var idleMs = (Stopwatch.GetTimestamp() - _lastTweenStepTs) / (double)Stopwatch.Frequency * 1000.0;
        if (idleMs > 200) StepTweens();
    }

    private void StepTweens()
    {
        _lastTweenStepTs = Stopwatch.GetTimestamp();

        
        
        List<SlideTween>? finished = null;

        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            var tw = _tweens[i];
            var p = tw.Ms <= 0
                ? 1
                : Math.Min(1, (Stopwatch.GetTimestamp() - tw.StartTs)
                              / (double)Stopwatch.Frequency * 1000.0 / tw.Ms);

            tw.Apply(tw.From + (tw.To - tw.From) * FluidEase(p));

            if (p >= 1)
            {
                _tweens.RemoveAt(i);
                (finished ??= new List<SlideTween>()).Add(tw);
            }
        }

        if (finished is not null)
        {
            foreach (var tw in finished) tw.Done?.Invoke();
        }

        if (_tweens.Count == 0)
        {
            UnhookTweenFrame();
            StopTweenWatch();
        }
    }

    
    
    
    
    
    
    
    
    private const double FluidX1 = 0.1, FluidY1 = 0.9, FluidX2 = 0.2, FluidY2 = 1.0;

    
    private static double BezierAxis(double a, double b, double t)
    {
        var m = 1 - t;
        return 3 * a * t * m * m + 3 * b * t * t * m + t * t * t;
    }

    
    
    
    
    private static double FluidEase(double p)
    {
        if (p <= 0) return 0;
        if (p >= 1) return 1;

        var lo = 0.0;
        var hi = 1.0;
        for (var i = 0; i < 18; i++)
        {
            var mid = (lo + hi) * 0.5;
            if (BezierAxis(FluidX1, FluidX2, mid) < p) lo = mid; else hi = mid;
        }
        return BezierAxis(FluidY1, FluidY2, (lo + hi) * 0.5);
    }

    
    
    
    
    
    
    
    private void AnimateHeight(FrameworkElement el, double to, int ms)
    {
        var from = el.Height;
        if (double.IsNaN(from)) from = 0;
        if (Math.Abs(from - to) < 0.5) return;

        StartTween(el, v => el.Height = v, from, to, ms, done: null);
    }

    
    
    
    
    
    private static void FadeElement(FrameworkElement el, double to, int ms)
    {
        if (Math.Abs(el.Opacity - to) < 0.01) return;

        var anim = new DoubleAnimation
        {
            From = el.Opacity,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        el.Opacity = to;                                
        Storyboard.SetTarget(anim, el);
        Storyboard.SetTargetProperty(anim, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    
    private static bool InsideButton(object? src)
    {
        var d = src as DependencyObject;
        while (d is not null)
        {
            if (d is ButtonBase) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    
    private void Log(string text)
    {
        try
        {
            Core.AppLog.Info("layout", text);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:1980", __ex); }
    }

    private void MoveTo(string id, int index)
    {
        var from = _ids.IndexOf(id);
        if (from >= 0)
        {
            if (from < index) index--;                  
            _ids.RemoveAt(from);
        }

        index = Math.Clamp(index, 0, _ids.Count);
        _ids.Insert(index, id);
        Save();
        Refresh();
    }

    

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string id) return;
        if (_ids.Remove(id)) { Save(); Refresh(); }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => Move(sender, -1);

    private void MoveDown_Click(object sender, RoutedEventArgs e) => Move(sender, +1);

    private void Move(object sender, int delta)
    {
        if (sender is not Button b || b.Tag is not string id) return;
        var i = _ids.IndexOf(id);
        if (i < 0) return;
        var j = i + delta;
        if (j < 0 || j >= _ids.Count) return;

        AnimateSwap(i, j);
    }

    
    
    
    
    
    
    
    
    
    private void AnimateSwap(int i, int j)
    {
        if (_swapping) return;
        if (i == j || i < 0 || j < 0 || i >= _tiles.Count || j >= _tiles.Count) return;
        if (_dragId is not null || _holeSlot >= 0) return;      

        var mover = _tiles[i];          
        var other = _tiles[j];
        var dy = (j - i) * GapDip;      

        SlideRow(mover, 0, animate: false);     
        SlideRow(other, 0, animate: false);
        Canvas.SetZIndex(mover, 1);
        _swapping = true;

        var left = 2;
        void Finish()
        {
            if (--left > 0) return;
            (_ids[i], _ids[j]) = (_ids[j], _ids[i]);
            Refresh();          
            Canvas.SetZIndex(mover, 0);
            _swapping = false;
            Save();
        }

        StartTween(mover, v => SetRowShift(mover, v), 0, dy, SwapMs, done: Finish);
        StartTween(other, v => SetRowShift(other, v), 0, -dy, SwapMs, done: Finish);
    }

    private void ResetDefault_Click(object sender, RoutedEventArgs e)
    {
        _ids.Clear();
        _ids.AddRange(SidebarModules.DefaultIds);
        Save();
        Refresh();
    }

    // ── 分类切换（2026-11-27）：只改 Visibility，不换页面 ──
    //   ⛔ 别改成 Frame.Navigate：模块库与预览在「应用扩展」里，导航会重建控件，
    //      拖拽中途被销毁、预览位置与滚动状态也会丢。




    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        if (ToolSidebarWindow.IsSidebarVisible) ToolSidebarWindow.HideSidebar();
        else ToolSidebarWindow.ShowSidebar();
        Refresh();
    }

    
    
    
    
    

    
    
    
    


    
    
    
    
    
    
    


    
    
    

    
    
    
    
    
    



    



    
    
    
    
    
    

    
    
    
    
    

    
    
    
    
    
    

    
    
    
    
    
    
    
    


    

    
    
    
    
    
    
    
    
    
    


    
    
    
    
    
    
    

    

    
    private static double DropDipScale(string? style) => style == "plain" ? 1.0 : DipScale;

    
    
    
    

    

    

    
    


    



}
