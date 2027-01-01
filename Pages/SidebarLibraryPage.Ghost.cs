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

public sealed partial class SidebarLibraryPage
{
    private void ShowGhost()
    {
        if (_dragId is null || SidebarModules.Find(_dragId) is not { } m) return;

        _ghostTileMode = _dragFromPreview;
        var w = _ghostTileMode ? TileW : (_srcW > 1 ? _srcW : TileW);
        var h = _ghostTileMode ? TileH : (_srcH > 1 ? _srcH : TileH);

        _ghostCard = GhostCardContent(m);
        _ghostTile = GhostTileContent(m);
        _ghostCard.Opacity = _ghostTileMode ? 0 : 1;
        _ghostTile.Opacity = _ghostTileMode ? 1 : 0;

        var layers = new Grid();
        layers.Children.Add(_ghostCard);
        layers.Children.Add(_ghostTile);

        var edge = new Border
        {
            BorderBrush = Br("ModCardStroke"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            IsHitTestVisible = false
        };
        _ghostRing = new Border
        {
            BorderBrush = Br("ModAccent"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            IsHitTestVisible = false
        };
        layers.Children.Add(edge);
        layers.Children.Add(_ghostRing);

        var ghost = new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(8),
            Background = Br("ModCardBg"),
            BorderThickness = new Thickness(0),
            Opacity = 0.95,
            Child = layers,
            Shadow = new ThemeShadow(),
            Translation = new Vector3(0, 0, 52)
        };

        _ghost = ghost;
        DragLayer.Children.Add(ghost);

        try
        {
            _ghostVisual = ElementCompositionPreview.GetElementVisual(ghost);
            _ghostVisual.CenterPoint = new Vector3((float)(w / 2), (float)(h / 2), 0);
        }
        catch { _ghostVisual = null; }

        HookGhostFrame();
        PlaceGhost();
        PopGhost(up: true);
    }

    private void PopGhost(bool up)
    {
        if (_ghostVisual is null) return;
        try
        {
            var comp = _ghostVisual.Compositor;
            var ease = comp.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

            var anim = comp.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(1f, up ? (float)LiftScale : 1f, ease);
            anim.Duration = TimeSpan.FromMilliseconds(up ? MorphMs : FlightMs);

            _ghostVisual.StartAnimation("Scale.X", anim);
            _ghostVisual.StartAnimation("Scale.Y", anim);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:1217", __ex); }
    }

    private FrameworkElement GhostCardContent(SidebarModule m)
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
            Text = m.Hint,
            FontSize = 11.5,
            Opacity = 0.65,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Br("ModTextDim")
        });

        var grid = new Grid { ColumnSpacing = 12, Margin = new Thickness(15, 0, 15, 0) };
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
            Glyph = "\uE710",
            FontSize = 13,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(badge, 2);
        grid.Children.Add(badge);
        return grid;
    }

    private FrameworkElement GhostTileContent(SidebarModule m)
    {
        var content = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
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
        return content;
    }

    private void MorphGhost(bool toTile)
    {
        if (_ghost is null || _ghostTileMode == toTile) return;
        _ghostTileMode = toTile;

        var toW = toTile ? TileW : (_srcW > 1 ? _srcW : TileW);
        var toH = toTile ? TileH : (_srcH > 1 ? _srcH : TileH);

        if (_ghostCard is not null) _ghostCard.Opacity = toTile ? 0 : 1;
        if (_ghostTile is not null) _ghostTile.Opacity = toTile ? 1 : 0;

        MorphSizeTo(toW, toH, MorphMs);
    }

    private void MorphSizeTo(double toW, double toH, int ms)
    {
        if (_ghost is not { } g) return;

        var fromW = g.ActualWidth > 0.5 ? g.ActualWidth : g.Width;
        var fromH = g.ActualHeight > 0.5 ? g.ActualHeight : g.Height;
        if (double.IsNaN(fromW) || fromW <= 0.5) fromW = toW;
        if (double.IsNaN(fromH) || fromH <= 0.5) fromH = toH;

        StartTween(g, t =>
        {
            g.Width = fromW + (toW - fromW) * t;
            g.Height = fromH + (toH - fromH) * t;
        }, 0, 1, ms, done: null);
    }

    private void HookGhostFrame()
    {
        if (_ghostFrameHooked) return;
        CompositionTarget.Rendering += OnGhostFrame;
        _ghostFrameHooked = true;
    }

    private void UnhookGhostFrame()
    {
        if (!_ghostFrameHooked) return;
        CompositionTarget.Rendering -= OnGhostFrame;
        _ghostFrameHooked = false;
    }

    private void OnGhostFrame(object? sender, object e) => PlaceGhost();

    private void PlaceGhost()
    {
        if (_ghost is null) return;
        var w = _ghost.ActualWidth > 0.5 ? _ghost.ActualWidth : _ghost.Width;
        var h = _ghost.ActualHeight > 0.5 ? _ghost.ActualHeight : _ghost.Height;

        if (_ghostVisual is not null)
            _ghostVisual.CenterPoint = new Vector3((float)(w / 2), (float)(h / 2), 0);
        Canvas.SetLeft(_ghost, _pointerInLayer.X - _grabRatio.X * w);
        Canvas.SetTop(_ghost, _pointerInLayer.Y - _grabRatio.Y * h);
    }

    private void HideGhost()
    {
        UnhookGhostFrame();

        _ghostVisual = null;
        if (_ghost is null) return;
        CancelTween(_ghost);
        DragLayer.Children.Remove(_ghost);
        _ghost = null;
        _ghostCard = null;
        _ghostTile = null;
        _ghostRing = null;
    }

    private void FlyGhost(Point to, double toW, double toH, Action onDone)
    {
        if (_ghost is null) { onDone(); return; }

        UnhookGhostFrame();
        var g = _ghost;
        _flying = true;

        var toTile = toW < 150;

        var fromX = Canvas.GetLeft(g); if (double.IsNaN(fromX)) fromX = 0;
        var fromY = Canvas.GetTop(g); if (double.IsNaN(fromY)) fromY = 0;
        var fromW = g.ActualWidth > 0.5 ? g.ActualWidth : toW;
        var fromH = g.ActualHeight > 0.5 ? g.ActualHeight : toH;

        var switched = _ghostTileMode == toTile;
        const double SizeFirst = 0.97;

        void Finish()
        {
            HideGhost();
            _flying = false;
        }

        void Land()
        {

            try { onDone(); }

            finally { SettleGhost(Finish); }
        }

        StartTween(g, t =>
        {
            var sizeT = Math.Min(1, t / SizeFirst);
            g.Width = fromW + (toW - fromW) * sizeT;
            g.Height = fromH + (toH - fromH) * sizeT;
            Canvas.SetLeft(g, fromX + (to.X - fromX) * t);
            Canvas.SetTop(g, fromY + (to.Y - fromY) * t);

            if (!switched && sizeT >= 1)
            {
                switched = true;
                _ghostTileMode = toTile;
                if (_ghostCard is not null) _ghostCard.Opacity = toTile ? 0 : 1;
                if (_ghostTile is not null) _ghostTile.Opacity = toTile ? 1 : 0;
            }
        }, 0, 1, FlightMs, done: Land);

        PopGhost(up: false);
    }

    private void SettleGhost(Action done)
    {
        if (_ghost is not { } g) { done(); return; }

        var ring = _ghostRing;
        var fromOpacity = g.Opacity;
        var fromZ = g.Translation.Z;

        try
        {
            if (_dropDip < 0.999 && _ghostVisual is { } vis)
            {
                var comp = vis.Compositor;
                var breathe = comp.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

                var dip = comp.CreateScalarKeyFrameAnimation();
                dip.InsertKeyFrame(0f, 1f);
                dip.InsertKeyFrame((float)DipAt, (float)_dropDip);
                dip.InsertKeyFrame(1f, 1f, breathe);
                dip.Duration = TimeSpan.FromMilliseconds(SettleMs);

                vis.StartAnimation("Scale.X", dip);
                vis.StartAnimation("Scale.Y", dip);
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:1521", __ex); }

        StartTween(g, t =>
        {
            try
            {
                g.Opacity = fromOpacity + (1.0 - fromOpacity) * t;
                if (ring is not null) ring.Opacity = 1 - t;
                if (fromZ > 0.5) g.Translation = new Vector3(0, 0, (float)(fromZ * (1 - t)));
            }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SidebarLibraryPage", "Pages/SidebarLibraryPage.xaml.cs:1532", __ex); }
        }, 0, 1, SettleMs, done: done);
    }
}
