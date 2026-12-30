using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
namespace Puls;

/// <summary>Egen topplinje som ligger skjult til musepekeren er helt øverst i vinduet.</summary>
public partial class MainWindow
{
    const double ShowZone = 16, ResizeZone = 5;

    void InitBar()
    {
        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaxButton.Click += (_, _) => ToggleMaximize();
        ExitButton.Click += (_, _) => Close();
        TopBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximize(); else BeginMoveDrag(e);
        };
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (!_set.HideBar || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            double y = e.GetPosition(Root).Y;
            if (y < ShowZone) ShowBar(true); else if (y > TopBar.Height) ShowBar(false);
        }, RoutingStrategies.Tunnel, true);
        // Windows' usynlige kant regnes som utenfor vinduet. Linja henger derfor igjen litt, så den ikke blinker der.
        var hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        hide.Tick += (_, _) => { hide.Stop(); if (_set.HideBar) ShowBar(false); };
        PointerExited += (_, _) => hide.Start();
        PointerEntered += (_, _) => hide.Stop();

        // Uten Windows' egen ramme må kantene fortsatt kunne dras for å endre vinduet.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (WindowState != WindowState.Normal || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var p = e.GetPosition(this);
            bool l = p.X < ResizeZone, r = p.X > Bounds.Width - ResizeZone, t = p.Y < ResizeZone, b = p.Y > Bounds.Height - ResizeZone;
            WindowEdge? edge = (l, r, t, b) switch
            {
                (true, _, true, _) => WindowEdge.NorthWest, (_, true, true, _) => WindowEdge.NorthEast,
                (true, _, _, true) => WindowEdge.SouthWest, (_, true, _, true) => WindowEdge.SouthEast,
                (true, _, _, _) => WindowEdge.West, (_, true, _, _) => WindowEdge.East,
                (_, _, true, _) => WindowEdge.North, (_, _, _, true) => WindowEdge.South,
                _ => null,
            };
            if (edge is not { } w) return;
            e.Handled = true;
            BeginResizeDrag(w, e);
        }, RoutingStrategies.Tunnel);
        // Et maksimert vindu går litt utenfor skjermen på Windows.
        PropertyChanged += (_, e) => { if (e.Property == OffScreenMarginProperty) Root.Margin = OffScreenMargin; };
    }

    void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void ShowBar(bool show)
    {
        TopBar.Opacity = show ? 1 : 0;
        TopBar.IsHitTestVisible = show;
    }
}
