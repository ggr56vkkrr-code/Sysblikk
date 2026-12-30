using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
namespace Puls;

/// <summary>Siste minutt som linje, 0–100 %. Hold musen over for å lese av et tidspunkt.</summary>
public class Sparkline : Control
{
    public const int Capacity = 60;
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<IBrush?> GridProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Grid));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Ink));
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Grid { get => GetValue(GridProperty); set => SetValue(GridProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    readonly List<double?> _values = [];
    double? _hoverX;

    static Sparkline() => AffectsRender<Sparkline>(StrokeProperty, GridProperty, InkProperty);

    public void Push(double? value)
    {
        _values.Add(value);
        if (_values.Count > Capacity) _values.RemoveAt(0);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); _hoverX = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hoverX = null; InvalidateVisual(); }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height, top = 4, bottom = h - 2;
        // Kortet skalerer alt det tegner. Strekene skal ikke bli like mye tykkere som teksten.
        double thin = 1 / Math.Sqrt(Math.Max(1, this.FindAncestorOfType<FitBox>()?.Zoom ?? 1));
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // gjør hele flaten følsom for musen
        ctx.DrawLine(new Pen(Grid, thin), new Point(0, bottom), new Point(w, bottom));
        foreach (double y in new[] { top, (top + bottom) / 2 }) // 100 og 50 %
            ctx.DrawLine(new Pen(Grid, thin, new DashStyle([4, 4], 0)), new Point(0, y), new Point(w, y));

        double step = (w - 6) / (Capacity - 1);
        double X(int i) => w - 5 - (_values.Count - 1 - i) * step;
        double Y(double v) => bottom - Math.Clamp(v, 0, 100) / 100 * (bottom - top);

        var pen = new Pen(Stroke, 2 * thin, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var fill = (Stroke as ISolidColorBrush)?.Color is { } c ? new SolidColorBrush(c, 0.12) : null;
        for (int start = 0; start < _values.Count; start++)
        {
            if (_values[start] is null) continue;
            int end = start;
            while (end + 1 < _values.Count && _values[end + 1] is not null) end++;
            if (end > start)
            {
                ctx.DrawGeometry(fill, null, Shape(start, end, true));
                ctx.DrawGeometry(null, pen, Shape(start, end, false));
            }
            start = end;
        }
        if (_values.Count > 0 && _values[^1] is { } last && _hoverX is null)
            ctx.DrawEllipse(Stroke, null, new Point(X(_values.Count - 1), Y(last)), 4 * thin, 4 * thin);

        if (_hoverX is { } hx && _values.Count > 0)
        {
            int i = Math.Clamp((int)Math.Round(_values.Count - 1 - (w - 5 - hx) / step), 0, _values.Count - 1);
            if (_values[i] is { } v)
            {
                double x = X(i);
                ctx.DrawLine(new Pen(Grid, 1), new Point(x, 0), new Point(x, bottom));
                ctx.DrawEllipse(Stroke, null, new Point(x, Y(v)), 4, 4);
                int ago = _values.Count - 1 - i;
                var text = new FormattedText($"{v:0} %  ·  {(ago == 0 ? "nå" : $"{ago} s siden")}",
                    System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(Font), 12, Ink);
                double tx = x + 10 + text.Width > w ? x - 10 - text.Width : x + 10;
                ctx.DrawText(text, new Point(Math.Max(0, tx), 0));
            }
        }

        StreamGeometry Shape(int a, int b, bool closed)
        {
            var g = new StreamGeometry();
            using var o = g.Open();
            o.BeginFigure(closed ? new Point(X(a), bottom) : new Point(X(a), Y(_values[a]!.Value)), closed);
            if (closed) o.LineTo(new Point(X(a), Y(_values[a]!.Value)));
            // Myk kurve gjennom alle målingene. Helningen er flat i topper og bunner, så kurven aldri viser mer enn det som ble målt.
            double third = step / 3;
            for (int i = a; i < b; i++)
                o.CubicBezierTo(new Point(X(i) + third, Y(_values[i]!.Value + Slope(i, a, b) / 3)),
                    new Point(X(i + 1) - third, Y(_values[i + 1]!.Value - Slope(i + 1, a, b) / 3)),
                    new Point(X(i + 1), Y(_values[i + 1]!.Value)));
            if (closed) o.LineTo(new Point(X(b), bottom));
            o.EndFigure(closed);
            return g;
        }
    }

    /// <summary>Endring per måling i punkt i (harmonisk snitt av endringene på hver side).</summary>
    double Slope(int i, int first, int last)
    {
        if (i == first || i == last) return 0;
        double before = _values[i]!.Value - _values[i - 1]!.Value, after = _values[i + 1]!.Value - _values[i]!.Value;
        return before * after <= 0 ? 0 : 2 * before * after / (before + after);
    }

    FontFamily Font => GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty);
}
