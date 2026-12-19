using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;
























public sealed partial class ToolSidebarWindow : Window
{

    private const double CollapseSlideMs = Services.Overlay.OverlayMotion.PanelFadeMs;

    private static readonly Dictionary<string, ToolSidebarWindow> _pool = new();

    static ToolSidebarWindow()
    {
        Services.Overlay.OverlayArbiter.Register(new SidebarOverlayEntry());
    }

    /// <summary>
    /// 侧栏接入共享浮层仲裁（2026-12-19，v1.3 开发清单 02）。
    /// 侧栏本身保留原有开关（<c>SidebarEnabled</c>）；仲裁只负责「同一时刻只有一个入口展开」。
    /// </summary>
    private sealed class SidebarOverlayEntry : Services.Overlay.IOverlayEntry
    {
        public Services.Overlay.OverlayKind Kind => Services.Overlay.OverlayKind.Sidebar;

        public bool IsExpanded
        {
            get
            {
                foreach (var w in _pool.Values)
                    if (w._expanded) return true;
                return false;
            }
        }

        public void CollapseFromArbiter()
        {
            foreach (var w in _pool.Values.ToList())
            {
                try { if (w._expanded) w.Collapse(); }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:84", __ex); }
            }
        }
    }

    private readonly string _edge;

    private AppWindow? _appWindow;

    private bool _expanded;

    private double _liveRatio = -1;

    private int _collapseEpoch;                            

    private bool _shownOnce;

    private bool _visible;

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _idle;

    public static bool SuppressAutoCollapse
    {
        get => DateTime.Now < _suppressUntil;
        set => _suppressUntil = value ? DateTime.Now.AddSeconds(SuppressMaxSeconds) : DateTime.MinValue;
    }

    private static DateTime _suppressUntil = DateTime.MinValue;

    private const int SuppressMaxSeconds = 15;

    public static Windows.Graphics.RectInt32? CurrentRect => RectOfInstance(AnchorInstance());

    public static Windows.Graphics.RectInt32? RectOf(string edge)
    {
        if (_pool.TryGetValue(edge, out var w) && w._visible) return RectOfInstance(w);
        return CurrentRect;
    }

    public static bool IsEdgePresent(string edge) => _pool.TryGetValue(edge, out var w) && w._visible;

    private static Windows.Graphics.RectInt32? RectOfInstance(ToolSidebarWindow? w)
    {
        if (w?._appWindow is null) return null;
        try
        {
            
            
            if (w._slideFrame is not null && w._restRect is { } rest) return rest;

            var pos = w._appWindow.Position;
            var size = w._appWindow.Size;
            return new Windows.Graphics.RectInt32(pos.X, pos.Y, size.Width, size.Height);
        }
        catch
        {
            return null;
        }
    }

    private static ToolSidebarWindow? AnchorInstance()
    {
        if (_pool.TryGetValue("right", out var r) && r._visible) return r;
        foreach (var w in _pool.Values) if (w._visible) return w;
        return null;
    }

    public static string CurrentEdge
    {
        get
        {
            try
            {
                var inst = AnchorInstance();
                if (inst is not null) return inst._edge;

                
                var want = DesiredEdges();
                return want.Contains("right") ? "right" : want[0];
            }
            catch
            {
                return "right";
            }
        }
    }

    private ToolSidebarWindow(string edge)
    {
        _edge = edge;
        InitializeComponent();

        
        _idle = DispatcherQueue.CreateTimer();
        _idle.Interval = TimeSpan.FromSeconds(10);
        _idle.IsRepeating = false;
        _idle.Tick += (_, _) => { if (_expanded && !App.Settings.Current.SidebarPinned && !SuppressAutoCollapse) Collapse(); };

        Configure();

        Core.AppLog.Info("exit", $"侧边栏实例已建 edge={_edge}");
        Closed += (_, _) =>
        {
            // 关窗即收干净：动画帧回调、看门狗与空闲计时器一并停掉（2026-12-19，清单 03）。
            try { StopSlide(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:188", __ex); }
            try { _idle.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:189", __ex); }
            ReleaseOpaqueHold();
            Core.AppLog.Info("exit", $"侧边栏 Closed edge={_edge}");
        };
    }

    public static void ShowSidebar()
    {
        if (!App.Settings.Current.SidebarEnabled)
        {
            App.Settings.Current.SidebarEnabled = true;
            App.Settings.Save();
        }
        foreach (var w in SyncInstances()) w.Present();
    }

    public static void HideSidebar()
    {
        foreach (var w in _pool.Values) w.HideSelf();
    }

    public static void CloseForExit()
    {
        foreach (var w in _pool.Values.ToList())
        {
            try { w.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:214", __ex); }
        }
        _pool.Clear();
        Core.AppLog.Info("exit", "侧边栏实例已请求 Close");
    }

    /// <summary>
    /// 关闭侧栏（总开关关掉）时释放窗口、计时器与置顶守卫登记（2026-12-19，v1.3 开发清单 02）。
    /// 仅隐藏会让窗口与计时器常驻，反复启停容易累积残留；重新打开时按需重建实例。
    /// </summary>
    private static void Teardown()
    {
        foreach (var w in _pool.Values.ToList())
        {
            try
            {
                w.StopSlide();
                w._idle.Stop();
                w.Close();
            }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:234", __ex); }
        }

        _pool.Clear();
        Services.Overlay.OverlayArbiter.NotifyCollapsed(Services.Overlay.OverlayKind.Sidebar);
    }

    private static List<ToolSidebarWindow> SyncInstances(string? ratioEdge = null, double ratio = -1)
    {
        var want = DesiredEdges();

        foreach (var kv in _pool)
            if (!want.Contains(kv.Key)) kv.Value.HideSelf();

        var list = new List<ToolSidebarWindow>();
        foreach (var e in want)
        {
            if (!_pool.TryGetValue(e, out var w))
            {
                w = new ToolSidebarWindow(e);
                _pool[e] = w;
            }

            
            if (ratioEdge == e && ratio >= 0)
                w._liveRatio = ratio;

            list.Add(w);
        }

        
        
        
        if (ratioEdge is null && App.Settings.Current.SidebarPosRatio >= 0)
        {
            foreach (var w in list) w._liveRatio = App.Settings.Current.SidebarPosRatio;
        }

        return list;
    }

    private static List<string> DesiredEdges()
    {
        if (IsFreeMode) return new List<string> { FreeEdgeSetting };

        return App.Settings.Current.SidebarEdge switch
        {
            "left" => new List<string> { "left" },
            "both" => new List<string> { "left", "right" },
            
            
            _ => new List<string> { "right" },
        };
    }

    private static string FreeEdgeSetting => App.Settings.Current.SidebarFreeEdge switch
    {
        "left" or "top" or "bottom" => App.Settings.Current.SidebarFreeEdge,
        _ => "right",
    };

    public static void CollapseAfterPopupsClosed()
    {
        foreach (var w in _pool.Values)
        {
            try
            {
                if (!w._visible || !w._expanded) continue;
                if (w._confirmFlyout is not null || w._securityFlyout is not null || w._pptFlyout is not null) continue;  
                if (App.Settings.Current.SidebarPinned) continue;
                w.Collapse();
            }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:306", __ex); }
        }
    }

    public static void CollapseForCapture()
    {
        foreach (var w in _pool.Values)
        {
            try
            {
                if (!w._expanded) continue;
                w.Collapse(animate: false);               
            }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:319", __ex); }
        }
    }

    public static bool IsSidebarVisible
    {
        get
        {
            foreach (var w in _pool.Values) if (w._visible) return true;
            return false;
        }
    }

    public static void ApplySetting(string? ratioEdge = null, double ratio = -1)
    {
        if (!App.Settings.Current.SidebarEnabled) { Teardown(); return; }
        foreach (var w in SyncInstances(ratioEdge, ratio))
        {
            w.Present();
            
            
            w.RebuildModules();
        }
    }

    public static void ApplyCollapsedGap()
    {
        foreach (var w in _pool.Values)
        {
            try { w.SnapToSetting(); }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:349", __ex); }
        }
    }

    public static void ApplyHeightRatio()
    {
        foreach (var w in _pool.Values)
        {
            try
            {
                if (!w._expanded) continue;
                w.SnapToSetting();
            }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:362", __ex); }
        }
    }

    private void SnapToSetting()
    {
        ApplyEdgeLayout();
        ApplySize();
        MoveToEdge();
    }

    private ToolSidebarWindow? Partner()
    {
        if (!IsDual) return null;
        var other = _edge == "left" ? "right" : "left";
        return _pool.TryGetValue(other, out var w) ? w : null;
    }

    private void Configure()
    {
        try
        {
            _appWindow = Services.Overlay.OverlayWindowHost.Attach(this);
            if (_appWindow is null)
            {
                Log("浮层窗口配置失败，侧边栏未初始化");
                return;
            }

            _appWindow.Title = "工具侧边栏";
            _appWindow.Closing += (_, _) => Core.AppLog.Info("exit", $"侧边栏 Closing edge={_edge}");

            
            
            
            Services.Overlay.OverlayWindowHost.ApplyAcrylic(this);
            ApplyPanelBrush();
            ThemeHost.Apply(Root, external: true);         
            BuildToolButtons();                            
            Root.PointerMoved += (_, _) => Touch();
            Root.PointerPressed += (_, _) => Touch();

            Activated += (_, args) =>
            {
                
                if (args.WindowActivationState == WindowActivationState.Deactivated
                    && _expanded && !_pressed && !App.Settings.Current.SidebarPinned && !SuppressAutoCollapse)
                    Collapse();
            };
            Root.ActualThemeChanged += (_, _) =>
            {
                ApplyPanelBrush();
                UpdatePinVisual();                         
                
                try
                {
                    WindowChrome.RemoveBorder(WindowNative.GetWindowHandle(this), rounded: _expanded,
                                              dark: Root.ActualTheme == ElementTheme.Dark);
                    RefreshWindowShape();                  
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:422", __ex); }
            };

            ApplyEdgeLayout();
        }
        catch (Exception ex)
        {
            Log("初始化失败: " + ex.Message);
        }
    }

    private void Present()
    {
        try
        {
            ApplyEdgeLayout();
            ApplySize();

            var hwnd = WindowNative.GetWindowHandle(this);

            
            HoldOpaqueForTransition();

            if (!_shownOnce)
            {
                _shownOnce = true;
                Activate();
            }
            else
            {
                
                ShowWindow(hwnd, SW_SHOW);
                SetForegroundWindow(hwnd);
            }

            _visible = true;
            Collapse(animate: false);                      

            if (_appWindow?.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = true;

            MoveToEdge();
            
            
            
            WindowChrome.RemoveBorder(hwnd, rounded: _expanded, dark: Root.ActualTheme == ElementTheme.Dark);
            RefreshWindowShape();                          
        }
        catch (Exception ex)
        {
            Log("显示失败: " + ex.Message);
        }
    }

    private void HideSelf()
    {
        if (!_visible) return;
        StopSlide();
        _visible = false;

        
        VolumeFlyoutGroup.CloseAll();

        try { ShowWindow(WindowNative.GetWindowHandle(this), SW_HIDE); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:484", __ex); }
    }

    private void Expand()
    {
        StopSlide();                                      
        _collapseEpoch++;                                 
        _expanded = true;
        Services.Overlay.OverlayArbiter.NotifyExpanded(Services.Overlay.OverlayKind.Sidebar);
        ResetPanelOpacity();

        
        
        HoldOpaqueForTransition();

        CollapsedView.Visibility = Visibility.Collapsed;
        ExpandedView.Visibility = Visibility.Visible;
        
        Panel.BorderThickness = new Thickness(1);
        ApplyScrollLimit();                               

        
        
        
        
        SlideInFromEdge();
        Touch();
    }

    private void Collapse(bool animate = true)
    {
        StopSlide();                                      
        _idle.Stop();

        
        
        if (!_expanded || ExpandedView.Visibility != Visibility.Visible || !animate)
        {
            FinishCollapse();
            return;
        }

        _expanded = false;                                
        var epoch = ++_collapseEpoch;
        
        if (SlideOutToEdge(() => { if (epoch == _collapseEpoch) FinishCollapse(fadeIn: true); })) return;
        FinishCollapse();                                 
    }

    private void FinishCollapse(bool fadeIn = false)
    {
        if (_expanded) return;

        Services.Overlay.OverlayArbiter.NotifyCollapsed(Services.Overlay.OverlayKind.Sidebar);

        
        if (fadeIn) SetPanelOpacity(0f);

        
        
        
        Panel.BorderThickness = new Thickness(0);

        ExpandedView.Visibility = Visibility.Collapsed;
        CollapsedView.Visibility = Visibility.Visible;

        
        
        
        
        
        
        
        
        PointInt32? slideFrom = null, slideTo = null;
        try
        {
            if (_appWindow is not null)
            {
                var size = CollapsedSize();
                var pos = EdgePosition(size.Width, size.Height);
                var startPos = fadeIn
                    ? OutwardOffset(pos, (IsFlat ? size.Height : size.Width) + 2)   
                    : pos;

                _appWindow.MoveAndResize(new RectInt32(startPos.X, startPos.Y, size.Width, size.Height));
                ApplyRoundRegion(size);                    

                if (fadeIn)
                {
                    slideFrom = startPos;
                    slideTo = pos;
                    _restRect = new Windows.Graphics.RectInt32(pos.X, pos.Y, size.Width, size.Height);  
                }
            }
        }
        catch (Exception ex)
        {
            Log("收尾落位失败: " + ex.Message);
        }

        if (fadeIn)
        {
            FadePanelToOpaque(CollapseSlideMs);
            if (slideFrom is { } f && slideTo is { } t) TweenWindow(f, t, CollapseSlideMs);
        }
        else ResetPanelOpacity();

        ReassertCollapsed();
    }

    private void Touch()
    {
        if (!_expanded || _pressed) return;
        if (App.Settings.Current.SidebarPinned) return;    
        _idle.Stop();
        _idle.Start();
    }

    private void Collapse_Click(object sender, RoutedEventArgs e) => Collapse();

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        var pinned = !App.Settings.Current.SidebarPinned;
        App.Settings.Current.SidebarPinned = pinned;
        App.Settings.Save();

        _idle.Stop();                       
        UpdatePinVisual();
        Touch();                            
        Log(pinned ? "常驻：开" : "常驻：关");
    }

    private void UpdatePinVisual()
    {
        try
        {
            var pinned = App.Settings.Current.SidebarPinned;
            if (_pinIcon is not null)
            {
                _pinIcon.Glyph = pinned ? "\uE840" : "\uE718";      

                if (pinned)
                {
                    _pinIcon.Foreground = new SolidColorBrush(AccentColor());
                }
                else
                {
                    
                    
                    
                    
                    
                    _pinIcon.ClearValue(FontIcon.ForegroundProperty);
                }
            }

            if (PinButton is not null)
                ToolTipService.SetToolTip(PinButton, pinned
                    ? "常驻中：展开后不会自动收起（再点一下松开）"
                    : "常驻：展开后不自动收起（手动点「收起」还是能收）");
        }
        catch (Exception ex)
        {
            Log("常驻外观更新失败: " + ex.Message);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!IsDual)
        {
            if (IsFreeMode) App.Settings.Current.SidebarFreeEdge = "right";
            else App.Settings.Current.SidebarEdge = "right";
        }

        App.Settings.Current.SidebarPosRatio = -1;
        App.Settings.Save();

        
        ApplySetting();
        Partner()?.SnapToSetting();
        Touch();
    }

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Current.SidebarEnabled = false;
        App.Settings.Save();
        ApplySetting();
    }

    private void OpenApp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            App.MainWindow?.ShowFromTray();
        }
        catch (Exception ex)
        {
            Log("打开主界面失败: " + ex.Message);
        }
    }

    private const int GwlExStyle = -20;

    private const int WsExToolWindow = 0x00000080;

    private const int SW_HIDE = 0;

    private const int SW_SHOW = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;

        public POINT(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_INFO
    {
        public uint pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public IntPtr sourceDevice;
        public IntPtr hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [DllImport("user32.dll")]
    private static extern bool GetPointerInfo(uint id, out POINTER_INFO pointerInfo);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const uint SwpNoSizeFlag = 0x0001;

    private const uint SwpNoMoveFlag = 0x0002;

    private const uint SwpNoZOrderFlag = 0x0004;

    private const uint SwpNoActivateFlag = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private static void Log(string message)
    {
        try
        {
            Core.AppLog.Info("sidebar", message);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ToolSidebarWindow", "Views/ToolSidebarWindow.xaml.cs:779", __ex); }
    }

}
