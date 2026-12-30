using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
namespace Puls;

/// <summary>Husker hvor vinduet sto, og åpner det der igjen.</summary>
public partial class MainWindow
{
    PixelPoint? _normalPosition;

    void InitPlacement()
    {
        if (_set is { X: { } x, Y: { } y })
        {
            var saved = new PixelPoint(x, y);
            if (Placement.IsReachable(saved, Width, Screens.All.Select(s => (s.WorkingArea, s.Scaling))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = saved;
            }
        }
        // Et minimert eller maksimert vindu melder også fra om posisjon, noen ganger før WindowState er oppdatert.
        // Derfor leses begge først når Windows er ferdig med endringen.
        PositionChanged += (_, _) => Dispatcher.UIThread.Post(TrackPosition);
        Opened += (_, _) => TrackPosition();
    }

    void TrackPosition()
    {
        if (IsVisible && WindowState == WindowState.Normal) _normalPosition = Position;
    }

    void SavePlacement()
    {
        TrackPosition();
        if (WindowState == WindowState.Normal) (_set.Width, _set.Height) = (Bounds.Width - PanelWidth, Bounds.Height);
        if (_normalPosition is { } p) (_set.X, _set.Y) = (p.X, p.Y);
        _set.Save();
    }
}

public static class Placement
{
    /// <summary>Så mye av topplinja må være synlig for at vinduet skal kunne dras videre.</summary>
    const double GripWidth = 80, GripHeight = 24;

    /// <summary>false når skjermen vinduet sto på er borte, eller topplinja ikke er til å få tak i.</summary>
    public static bool IsReachable(PixelPoint position, double width, IEnumerable<(PixelRect Area, double Scaling)> screens) =>
        screens.Any(s =>
        {
            var grip = new PixelRect(position, PixelSize.FromSize(new Size(width, GripHeight), s.Scaling)).Intersect(s.Area);
            return grip.Width >= GripWidth * s.Scaling && grip.Height >= GripHeight / 2 * s.Scaling;
        });
}
