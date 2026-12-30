namespace Puls;

public record struct Cell(int X, int Y, int W, int H)
{
    public readonly int Right => X + W;
    public readonly int Bottom => Y + H;
    public readonly bool Overlaps(Cell o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public readonly bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
    public readonly bool Valid => X >= 0 && Y >= 0 && W >= CardLayout.MinW && H >= CardLayout.MinH && Right <= CardLayout.Size && Bottom <= CardLayout.Size;
}

[Flags] public enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

/// <summary>
/// Plassering av kort i et rutenett på 24 x 24 som alltid fyller vinduet. Kort overlapper aldri.
/// Alle metoder får synlige kort og gir et nytt oppsett, så et drag kan regnes ut på nytt fra start for hver bevegelse.
/// </summary>
public static class CardLayout
{
    public const int Size = 24, MinW = 4, MinH = 3;

    public static readonly Dictionary<string, (string Label, Dictionary<string, Cell> Cells)> Presets = new()
    {
        ["standard"] = ("Standard", new()
        {
            ["cpu"] = new(0, 0, 12, 16), ["gpu"] = new(12, 0, 12, 16),
            ["ram"] = new(0, 16, 6, 8), ["disk"] = new(6, 16, 6, 8), ["net"] = new(12, 16, 6, 8), ["apps"] = new(18, 16, 6, 8),
        }),
        ["column"] = ("Smal søyle", new()
        {
            ["cpu"] = new(0, 0, 24, 7), ["gpu"] = new(0, 7, 24, 7),
            ["ram"] = new(0, 14, 12, 5), ["disk"] = new(12, 14, 12, 5), ["net"] = new(0, 19, 12, 5), ["apps"] = new(12, 19, 12, 5),
        }),
        ["wide"] = ("Bred", new()
        {
            ["cpu"] = new(0, 0, 8, 24), ["gpu"] = new(8, 0, 8, 24),
            ["ram"] = new(16, 0, 4, 12), ["disk"] = new(20, 0, 4, 12), ["net"] = new(16, 12, 4, 12), ["apps"] = new(20, 12, 4, 12),
        }),
    };

    public static Dictionary<string, Cell> Preset(string key, IEnumerable<string> hidden) =>
        hidden.Aggregate(new Dictionary<string, Cell>(Presets[key].Cells), Hide);

    public static bool IsValid(Dictionary<string, Cell> c) =>
        c.Values.All(v => v.Valid) && !c.Any(a => c.Any(b => a.Key != b.Key && a.Value.Overlaps(b.Value)));

    /// <summary>Flytter en eller flere kanter til (x, y). Naboer gir plass til de er på minstemålet, da stopper kanten.</summary>
    public static Dictionary<string, Cell> Resize(Dictionary<string, Cell> start, string id, Edge edges, int x, int y)
    {
        var r = new Dictionary<string, Cell>(start);
        if (edges.HasFlag(Edge.Right)) Pull(r, id, x, MinW, c => c, c => c);
        if (edges.HasFlag(Edge.Left)) Pull(r, id, Size - x, MinW, MirrorX, MirrorX);
        if (edges.HasFlag(Edge.Bottom)) Pull(r, id, y, MinH, Turn, Turn);
        if (edges.HasFlag(Edge.Top)) Pull(r, id, Size - y, MinH, c => MirrorX(Turn(c)), c => Turn(MirrorX(c)));
        return r;
    }

    static Cell MirrorX(Cell c) => c with { X = Size - c.Right };
    static Cell Turn(Cell c) => new(c.Y, c.X, c.H, c.W);

    /// <summary>Drar høyre kant. De andre kantene er samme regnestykke, speilet eller snudd.</summary>
    static void Pull(Dictionary<string, Cell> cells, string id, int right, int min, Func<Cell, Cell> to, Func<Cell, Cell> from)
    {
        var a = to(cells[id]);
        right = Math.Clamp(right, a.X + min, Size);
        var ahead = cells.Where(c => c.Key != id).Select(c => (c.Key, Cell: to(c.Value)))
            .Where(c => c.Cell.X >= a.Right && c.Cell.Y < a.Bottom && a.Y < c.Cell.Bottom).ToList();
        foreach (var o in ahead) right = Math.Min(right, Math.Max(a.Right, o.Cell.Right - min));
        foreach (var o in ahead.Where(o => o.Cell.X < right))
            cells[o.Key] = from(o.Cell with { X = right, W = o.Cell.Right - right });
        cells[id] = from(a with { W = right - a.X });
    }

    /// <summary>
    /// Flytter et kort. Slippes det på et annet kort, bytter de plass. Slippes det på ledig plass
    /// som er for liten, krympes det til å passe. (px, py) er musens posisjon i ruter.
    /// </summary>
    public static Dictionary<string, Cell> Move(Dictionary<string, Cell> start, string id, int x, int y, double px, double py)
    {
        var r = new Dictionary<string, Cell>(start);
        var a = start[id];
        var others = start.Where(c => c.Key != id).ToList();
        if (others.FirstOrDefault(c => c.Value.Contains(px, py)) is { Key: { } hit } under)
        {
            (r[id], r[hit]) = (under.Value, a);
            return r;
        }
        var target = a with { X = Math.Clamp(x, 0, Size - a.W), Y = Math.Clamp(y, 0, Size - a.H) };
        var cells = others.Select(c => c.Value).ToList();
        r[id] = (a.Contains(px, py) ? null : Avoid(target, cells)) ?? NearestFree(target, cells) ?? a;
        return r;
    }

    public static Dictionary<string, Cell> Hide(Dictionary<string, Cell> start, string id)
    {
        var r = new Dictionary<string, Cell>(start);
        if (!r.Remove(id, out var gap)) return r;
        (Func<Cell, Cell> To, Func<Cell, Cell> From)[] sides =
            [(c => c, c => c), (MirrorX, MirrorX), (Turn, Turn), (c => MirrorX(Turn(c)), c => Turn(MirrorX(c)))];
        foreach (var (to, from) in sides)
        {
            // Naboene på én side vokser inn i hullet hvis de til sammen dekker hele siden nøyaktig.
            var g = to(gap);
            var side = r.Select(c => (c.Key, Cell: to(c.Value)))
                .Where(c => c.Cell.Right == g.X && c.Cell.Y < g.Bottom && g.Y < c.Cell.Bottom).ToList();
            if (side.Sum(c => c.Cell.H) != g.H || side.Any(c => c.Cell.Y < g.Y || c.Cell.Bottom > g.Bottom)) continue;
            foreach (var c in side) r[c.Key] = from(c.Cell with { W = c.Cell.W + g.W });
            break;
        }
        return r;
    }

    /// <summary>Viser et kort på den gamle plassen sin hvis de andre kan gi rom, ellers der det er plass.</summary>
    public static Dictionary<string, Cell> Show(Dictionary<string, Cell> start, string id, Cell wanted)
    {
        var r = new Dictionary<string, Cell>(start);
        bool ok = true;
        foreach (var (key, c) in start.Where(c => c.Value.Overlaps(wanted)))
            if (Avoid(c, [wanted]) is { } cut) r[key] = cut; else ok = false;
        if (ok) { r[id] = wanted; return r; }

        r = new(start);
        for (var size = wanted; ; size = size with { W = Math.Max(MinW, size.W - 1), H = Math.Max(MinH, size.H - 1) })
        {
            size = size with { X = Math.Min(size.X, Size - size.W), Y = Math.Min(size.Y, Size - size.H) };
            if (NearestFree(size, start.Values.ToList()) is { } free) { r[id] = free; return r; }
            if (size.W == MinW && size.H == MinH) break;
        }
        // Fullt: del det største kortet i to.
        var (big, b) = start.Where(c => c.Value.W >= 2 * MinW || c.Value.H >= 2 * MinH).MaxBy(c => c.Value.W * c.Value.H);
        if (b.W >= 2 * MinW)
            (r[big], r[id]) = (b with { W = b.W - b.W / 2 }, b with { X = b.Right - b.W / 2, W = b.W / 2 });
        else
            (r[big], r[id]) = (b with { H = b.H - b.H / 2 }, b with { Y = b.Bottom - b.H / 2, H = b.H / 2 });
        return r;
    }

    /// <summary>Kutter kortet minst mulig så det går klar av de andre. null hvis det blir for lite.</summary>
    static Cell? Avoid(Cell c, IEnumerable<Cell> others)
    {
        foreach (var o in others)
        {
            if (!c.Overlaps(o)) continue;
            Cell[] cuts =
            [
                c with { W = o.X - c.X }, c with { X = o.Right, W = c.Right - o.Right },
                c with { H = o.Y - c.Y }, c with { Y = o.Bottom, H = c.Bottom - o.Bottom },
            ];
            var ok = cuts.Where(k => k.Valid).ToList();
            if (ok.Count == 0) return null;
            c = ok.MaxBy(k => k.W * k.H);
        }
        return c;
    }

    static Cell? NearestFree(Cell c, List<Cell> others)
    {
        Cell? best = null;
        int bestD = int.MaxValue;
        for (int x = 0; x <= Size - c.W; x++)
            for (int y = 0; y <= Size - c.H; y++)
            {
                int d = (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y);
                var k = c with { X = x, Y = y };
                if (d < bestD && !others.Any(k.Overlaps)) (best, bestD) = (k, d);
            }
        return best;
    }
}
