using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
namespace Puls;

/// <summary>Viser kortene i rutenettet og lar brukeren dra dem rundt eller strekke kantene.</summary>
public class Dashboard : Panel
{
    const double Grip = 8, Threshold = 6;
    static readonly Cursor Default = new(StandardCursorType.Arrow), Moving = new(StandardCursorType.SizeAll),
        Horizontal = new(StandardCursorType.SizeWestEast), Vertical = new(StandardCursorType.SizeNorthSouth),
        Falling = new(StandardCursorType.TopLeftCorner), Rising = new(StandardCursorType.TopRightCorner);

    Dictionary<string, Cell> _cells = [];
    Drag? _drag;

    sealed record Drag(string Id, Edge Edges, Point From, Rect Rect, Dictionary<string, Cell> Start, IPointer Pointer)
    {
        public bool Active;
        public Point Now = From;
    }

    double _gap = 12;
    /// <summary>Avstanden mellom kortene.</summary>
    public double Gap { get => _gap; set { if (_gap != value) { _gap = value; InvalidateMeasure(); } } }
    public IBrush? Outline { get; set; }
    public bool Locked { get; set; }
    public event Action<Dictionary<string, Cell>>? Changed;

    /// <summary>Synlige kort. Barna kjennes igjen på Tag.</summary>
    public Dictionary<string, Cell> Cells
    {
        get => _cells;
        set { Cancel(); _cells = value; Refresh(); }
    }

    /// <summary>Stiplet ramme der kortet lander når det slippes.</summary>
    readonly Avalonia.Controls.Shapes.Rectangle _target = new()
        { StrokeThickness = 2, StrokeDashArray = [4, 3], RadiusX = 12, RadiusY = 12, IsHitTestVisible = false, IsVisible = false };

    public Dashboard()
    {
        Background = Brushes.Transparent; // så mellomrommene også merker musen
        Children.Add(_target);
    }

    bool MovingCard => _drag is { Active: true, Edges: Edge.None };

    void Refresh()
    {
        foreach (var c in Children)
            if (c.Tag is string id) c.IsVisible = _cells.ContainsKey(id);
        _target.IsVisible = MovingCard;
        _target.Stroke = Outline;
        InvalidateMeasure();
        InvalidateArrange();
    }

    Rect RectOf(Cell c, Size s)
    {
        double u = (s.Width + Gap) / CardLayout.Size, v = (s.Height + Gap) / CardLayout.Size;
        return new Rect(c.X * u, c.Y * v, Math.Max(0, c.W * u - Gap), Math.Max(0, c.H * v - Gap));
    }

    protected override Size MeasureOverride(Size available)
    {
        var s = new Size(double.IsFinite(available.Width) ? available.Width : 800, double.IsFinite(available.Height) ? available.Height : 480);
        ShareTextScale(s);
        foreach (var c in Children)
            if (CellOf(c) is { } cell) c.Measure(SizeFor(c, cell, s));
        return s;
    }

    /// <summary>
    /// Kortene deler tekststørrelse, så like ting er like store på tvers av dem. Den følger det trangeste kortet,
    /// men et enkelt lite kort får ikke trekke ned resten: det blir heller mindre enn de andre.
    /// </summary>
    void ShareTextScale(Size s)
    {
        var cards = Children.OfType<Border>().Where(b => b.Child is FitBox && CellOf(b) is not null)
            .Select(b => (Border: b, Fit: (FitBox)b.Child!, Size: SizeFor(b, CellOf(b)!.Value, s).Deflate(b.Padding))).ToList();
        if (cards.Count == 0) return;
        var wanted = cards.Select(c => c.Fit.WantedScale(c.Size)).Order().ToList();
        double shared = Math.Max(wanted[0], 0.7 * wanted[wanted.Count / 2]);
        foreach (var c in cards)
        {
            if (c.Fit.MaxScale == shared) continue;
            c.Fit.MaxScale = shared;
            c.Border.InvalidateMeasure();
        }
    }

    protected override Size ArrangeOverride(Size s)
    {
        foreach (var c in Children)
        {
            if (CellOf(c) is not { } cell) continue;
            bool floating = Floats(c);
            var size = SizeFor(c, cell, s);
            c.ZIndex = floating ? 1 : 0;
            c.Opacity = floating ? 0.85 : 1;
            c.Arrange(new Rect(floating ? _drag!.Rect.Position + (_drag.Now - _drag.From) : RectOf(cell, s).Position, size));
        }
        return s;
    }

    Cell? CellOf(Control c) => c == _target
        ? MovingCard ? _cells[_drag!.Id] : null
        : c.Tag is string id && _cells.TryGetValue(id, out var cell) ? cell : null;

    bool Floats(Control c) => MovingCard && c.Tag is string id && id == _drag!.Id;
    Size SizeFor(Control c, Cell cell, Size s) => Floats(c) ? _drag!.Rect.Size : RectOf(cell, s).Size;

    (string Id, Edge Edges)? Hit(Point p)
    {
        foreach (var (id, cell) in _cells)
        {
            var r = RectOf(cell, Bounds.Size);
            if (!r.Inflate(Gap / 2).Contains(p)) continue;
            var e = Edge.None;
            if (p.X < r.X + Grip) e |= Edge.Left; else if (p.X > r.Right - Grip) e |= Edge.Right;
            if (p.Y < r.Y + Grip) e |= Edge.Top; else if (p.Y > r.Bottom - Grip) e |= Edge.Bottom;
            return (id, e);
        }
        return null;
    }

    public string? CardAt(Point p) => Hit(p)?.Id;

    static Cursor CursorFor(Edge e) => e switch
    {
        Edge.None => Default,
        Edge.Left or Edge.Right => Horizontal,
        Edge.Top or Edge.Bottom => Vertical,
        Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => Falling,
        _ => Rising,
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (Locked || e.Handled || _drag is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Hit(p) is not { } hit) return;
        _drag = new Drag(hit.Id, hit.Edges, p, RectOf(_cells[hit.Id], Bounds.Size), _cells, e.Pointer);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag is not { } d)
        {
            Cursor = !Locked && Hit(p) is { } h ? CursorFor(h.Edges) : Default;
            return;
        }
        d.Now = p;
        var delta = p - d.From;
        if (!d.Active && Math.Abs(delta.X) + Math.Abs(delta.Y) < Threshold) return;
        d.Active = true;
        double u = (Bounds.Width + Gap) / CardLayout.Size, v = (Bounds.Height + Gap) / CardLayout.Size;
        var a = d.Start[d.Id];
        int dx = (int)Math.Round(delta.X / u), dy = (int)Math.Round(delta.Y / v);
        if (d.Edges == Edge.None)
        {
            Cursor = Moving;
            _cells = CardLayout.Move(d.Start, d.Id, a.X + dx, a.Y + dy, p.X / u, p.Y / v);
        }
        else
            _cells = CardLayout.Resize(d.Start, d.Id, d.Edges,
                (d.Edges.HasFlag(Edge.Left) ? a.X : a.Right) + dx, (d.Edges.HasFlag(Edge.Top) ? a.Y : a.Bottom) + dy);
        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is not { } d) return;
        _drag = null;
        d.Pointer.Capture(null);
        Cursor = Default;
        Refresh();
        if (d.Active) Changed?.Invoke(_cells);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); Cancel(); }

    /// <summary>Avbryter et drag og legger kortene tilbake.</summary>
    public bool Cancel()
    {
        if (_drag is not { } d) return false;
        _drag = null;
        _cells = d.Start;
        d.Pointer.Capture(null);
        Cursor = Default;
        Refresh();
        return true;
    }
}

/// <summary>Et oppsett av innholdet i et kort. Bredde og høyde er den minste plassen det trenger uten å skaleres ned.</summary>
public sealed record CardShape(double Width, double Height, Action Place)
{
    public double Fit(Size s) => Math.Min(s.Width / Width, s.Height / Height);
}

/// <summary>Velger oppsettet som passer best til formen på kortet, og skalerer det så det fyller kortet.</summary>
public class FitBox : Decorator
{
    public static readonly StyledProperty<double> TextScaleProperty = AvaloniaProperty.Register<FitBox, double>(nameof(TextScale), 1);
    public double TextScale { get => GetValue(TextScaleProperty); set => SetValue(TextScaleProperty, value); }
    /// <summary>Hvor mye av plassen innholdet bruker i store kort ved vanlig tekststørrelse. Resten blir luft eller graf.</summary>
    public double Fill { get; set; } = 0.88;

    CardShape[] _shapes = [];
    CardShape? _current;
    public CardShape[] Shapes
    {
        get => _shapes;
        set { _shapes = value; _current = null; InvalidateMeasure(); }
    }

    static FitBox() => AffectsMeasure<FitBox>(TextScaleProperty);

    double _maxScale = double.PositiveInfinity;
    /// <summary>Den felles skalaen som <see cref="Dashboard"/> setter.</summary>
    public double MaxScale { get => _maxScale; set { _maxScale = value; InvalidateMeasure(); } }
    /// <summary>Skalaen innholdet tegnes med nå.</summary>
    public double Zoom { get; private set; } = 1;

    CardShape? Best(Size s) => _shapes.MaxBy(x => x.Fit(s));
    /// <summary>Skalaen kortet ville valgt alene.</summary>
    public double WantedScale(Size s)
    {
        double fit = Best(s)?.Fit(s) ?? 1;
        return Math.Clamp(Math.Min(fit, TextScale * Math.Max(1, fit * Fill)), 0.1, 8);
    }

    CardShape[] _compact = [];
    /// <summary>Oppsett med bare det viktigste. Brukes når brukeren vil ha større tekst enn det vanlige oppsettet har plass til.</summary>
    public CardShape[] Compact { get => _compact; set { _compact = value; InvalidateMeasure(); } }

    double _cardScale = 1;
    /// <summary>Brukerens egen tekststørrelse for dette kortet. Den påvirker ikke de andre kortene.</summary>
    public double CardScale { get => _cardScale; set { if (_cardScale != value) { _cardScale = value; InvalidateMeasure(); } } }
    /// <summary>Teksten kan ikke bli større uten at kortet blir større.</summary>
    public bool IsFull { get; private set; }

    (CardShape? Shape, double Scale) Pick(Size s)
    {
        var shape = Best(s);
        double fit = shape?.Fit(s) ?? 1, target = Math.Min(WantedScale(s), MaxScale) * CardScale;
        if (target > fit && _compact.MaxBy(x => x.Fit(s)) is { } small && small.Fit(s) > fit) (shape, fit) = (small, small.Fit(s));
        IsFull = target >= fit;
        return (shape, Math.Max(0.05, Math.Min(target, fit)));
    }

    protected override Size MeasureOverride(Size s)
    {
        var (shape, scale) = Pick(s);
        if (shape is not null && shape != _current)
        {
            _current = shape;
            shape.Place();
        }
        Child?.Measure(s / scale);
        return default; // kortet bestemmer størrelsen, ikke innholdet
    }

    protected override Size ArrangeOverride(Size s)
    {
        if (Child is not { } c) return s;
        double k = Zoom = Pick(s).Scale;
        c.RenderTransformOrigin = RelativePoint.TopLeft;
        c.RenderTransform = new ScaleTransform(k, k);
        c.Arrange(new Rect(s / k));
        return s;
    }
}

/// <summary>Lar et tall vokse til å fylle plassen det får, uten at resten av kortet blir større.</summary>
public class GrowBox : Decorator
{
    /// <summary>Plassen det bredeste tallet trenger, målt i skriftstørrelser. Uten den ville tallet hoppet i størrelse når det endrer seg.</summary>
    public double Ems { get; set; } = 2.8;
    /// <summary>Hvor mye tallet får vokse.</summary>
    public double Max { get; set; } = 3;
    /// <summary>Det samme i en rad som får høyden fra tallet, der bare bredden setter grensen.</summary>
    const double MaxInAutoRow = 1.3;
    public bool AlignRight { get; set; }
    public bool GrowInAutoRow { get; set; }

    double Needed(Control c) => Math.Max(c.DesiredSize.Width, Ems * ((TextBlock)c).FontSize);

    protected override Size MeasureOverride(Size s)
    {
        if (Child is not { } c) return default;
        c.Measure(Size.Infinity);
        double k = double.IsInfinity(s.Height) && double.IsFinite(s.Width) && GrowInAutoRow ? Math.Clamp(s.Width / Needed(c), 1, MaxInAutoRow) : 1;
        return new Size(Math.Min(c.DesiredSize.Width, s.Width), Math.Min(c.DesiredSize.Height * k, s.Height));
    }

    protected override Size ArrangeOverride(Size s)
    {
        if (Child is not TextBlock c) return s;
        var d = c.DesiredSize;
        // Har brukeren valgt mindre tekst, skal ikke tallet vokse og spise opp forskjellen.
        double smaller = this.FindAncestorOfType<FitBox>() is { } f ? Math.Min(1, f.CardScale * f.TextScale) : 1;
        // I en høy rad får tallet litt luft over og under.
        double high = s.Height / Math.Max(1, d.Height), k = Math.Clamp(Math.Min(s.Width / Needed(c), GrowInAutoRow ? high : high * 0.85) * smaller, 1, Max);
        c.RenderTransformOrigin = RelativePoint.TopLeft;
        c.RenderTransform = new ScaleTransform(k, k);
        c.Arrange(new Rect(new Point(AlignRight ? s.Width - d.Width * k : 0, (s.Height - d.Height * k) / 2), d));
        return s;
    }
}
