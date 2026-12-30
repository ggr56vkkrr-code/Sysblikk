using System.Text.Json;
using System.Text.Json.Serialization;
namespace Puls;

public class Settings
{
    public static readonly string[] Cards = ["cpu", "gpu", "ram", "disk", "net", "apps"];

    public const double MinCardScale = 0.5, MaxCardScale = 2.5;

    public string Theme { get; set; } = "system";
    public string Accent { get; set; } = "blue";
    public double Radius { get; set; } = 16;
    public double Scale { get; set; } = 1;
    /// <summary>Egen tekststørrelse per kort, oppå <see cref="Scale"/>. Kort som mangler her, bruker 1.</summary>
    public Dictionary<string, double> CardScale { get; set; } = [];
    public bool Topmost { get; set; }
    /// <summary>Be om administrator ved oppstart når PawnIO er installert, så prosessortemperaturen er der med en gang.</summary>
    public bool AutoAdmin { get; set; } = true;
    /// <summary>Hent nye versjoner fra GitHub og installer dem når programmet lukkes.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>La Sysblikk styre RGB-lysene. Av til brukeren velger en farge.</summary>
    public bool RgbOn { get; set; }
    /// <summary>Felles farge. Tom til brukeren velger en: da er lys uten egen farge i fred.</summary>
    public string? RgbColor { get; set; }
    /// <summary>Egen farge per enhet eller del av en enhet. Nøklene kommer fra RgbControl.</summary>
    public Dictionary<string, string> RgbParts { get; set; } = [];
    public bool Details { get; set; } = true;
    public bool Graphs { get; set; } = true;
    public bool Uptime { get; set; } = true;
    /// <summary>Standardoppsettet velger selv en smal utgave i smale vinduer. Slås av når brukeren flytter noe.</summary>
    public bool AutoLayout { get; set; } = true;
    public bool HideBar { get; set; } = true;
    public bool Locked { get; set; }
    /// <summary>Alle kort, også skjulte: de husker plassen sin til de vises igjen.</summary>
    public Dictionary<string, Cell> Cells { get; set; } = new(CardLayout.Presets["standard"].Cells);
    public List<string> Hidden { get; set; } = [];
    public double Width { get; set; } = 860;
    public double Height { get; set; } = 540;
    /// <summary>Øvre venstre hjørne i skjermpiksler. Tom til vinduet har vært lukket én gang.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }

    // Mappa heter fortsatt Puls, slik at lagrede innstillinger overlever at programmet bytter navn.
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Puls", "settings.json");

    public static Settings Load()
    {
        try { return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new()).Cleaned(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Filen kan være redigert for hånd eller komme fra en annen versjon.</summary>
    Settings Cleaned()
    {
        Hidden = (Hidden ?? []).Where(Cards.Contains).Distinct().ToList();
        Cells ??= [];
        if (Cards.Any(c => !Cells.TryGetValue(c, out var cell) || !cell.Valid) || !CardLayout.IsValid(Visible))
        {
            UsePreset("standard");
        }
        if (!Themes.All.ContainsKey(Theme ?? "")) Theme = "system";
        if (!Themes.Accents.ContainsKey(Accent ?? "")) Accent = "blue";
        // 1.6.0 lagret hvitt som standard, også når ingen hadde valgt det.
        if (!Avalonia.Media.Color.TryParse(RgbColor, out _) || (!RgbOn && RgbColor == "#ffffff")) RgbColor = null;
        RgbParts = (RgbParts ?? []).Where(p => Avalonia.Media.Color.TryParse(p.Value, out _)).ToDictionary();
        Radius = Math.Clamp(Radius, 0, 28);
        Scale = Math.Clamp(Scale, 0.8, 1.4);
        CardScale = (CardScale ?? []).Where(c => Cards.Contains(c.Key)).ToDictionary(c => c.Key, c => Math.Clamp(c.Value, MinCardScale, MaxCardScale));
        Width = Math.Clamp(Width, 240, 4000);
        Height = Math.Clamp(Height, 160, 3000);
        return this;
    }

    [JsonIgnore] public Dictionary<string, Cell> Visible => Cells.Where(c => !Hidden.Contains(c.Key)).ToDictionary();
    public void UsePreset(string key)
    {
        Cells = new(CardLayout.Presets[key].Cells);
        Store(CardLayout.Preset(key, Hidden));
        AutoLayout = key == "standard";
    }

    public void Store(Dictionary<string, Cell> visible)
    {
        Cells = new(Cells);
        foreach (var (id, c) in visible) Cells[id] = c;
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true, IgnoreReadOnlyProperties = true }));
            File.Move(tmp, FilePath, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

public record Palette(string Label, bool Dark, string Plane, string Card, string Line, string Ink, string Ink2);

public static class Themes
{
    static readonly Palette Light = new("Lys", false, "#f3f4f6", "#ffffff", "#e7e7e7", "#191919", "#666666");
    static readonly Palette Dark = new("Mørk", true, "#0b0b0b", "#191919", "#303030", "#efefef", "#9c9c9c");

    /// <summary>null betyr: følg Windows.</summary>
    public static readonly Dictionary<string, Palette?> All = new()
    {
        ["system"] = null, ["light"] = Light, ["dark"] = Dark,
        ["midnight"] = new("Midnatt", true, "#0b1220", "#141d30", "#2a3751", "#e9eef8", "#9aa7bf"),
        ["sand"] = new("Sand", false, "#f1ebe0", "#fbf8f2", "#e4dccd", "#2a241b", "#6b6252"),
    };

    public static readonly Dictionary<string, (string Label, string Light, string Dark)> Accents = new()
    {
        ["blue"] = ("Blå", "#257de0", "#338ced"), ["aqua"] = ("Turkis", "#00b894", "#00a888"),
        ["green"] = ("Grønn", "#008a17", "#0aac23"), ["violet"] = ("Lilla", "#6a4ce2", "#9887ef"),
        ["magenta"] = ("Rosa", "#ee7fac", "#e24d8b"), ["orange"] = ("Oransje", "#f47230", "#e76624"),
    };

    public static Palette Resolve(string theme, bool systemDark) => All[theme] ?? (systemDark ? Dark : Light);
}
