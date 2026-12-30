using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
namespace Puls;

/// <summary>Tynn fyllingsgrad, 0–100 %.</summary>
public class Meter : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Meter, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<Meter, IBrush?>(nameof(Track));
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<Meter, double>(nameof(Value));
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    static Meter() => AffectsRender<Meter>(FillProperty, TrackProperty, ValueProperty);

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        ctx.DrawRectangle(Track, null, new Rect(0, 0, w, h), h / 2, h / 2);
        if (Value > 0) ctx.DrawRectangle(Fill, null, new Rect(0, 0, Math.Clamp(w * Value / 100, Math.Min(h, w), w), h), h / 2, h / 2);
    }
}
