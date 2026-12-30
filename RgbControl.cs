namespace Puls;

public enum RgbAction { None, GetIcueFile, StartOpenRgb, GetOpenRgb }

/// <summary>Et råd til brukeren. Warn betyr at noe hindrer lysene i å virke som de skal.</summary>
public record RgbNote(string Text, bool Warn = false, RgbAction Action = RgbAction.None, string ActionText = "");
public record RgbDevice(string Name, string Via, string Note = "", bool Ok = true);
public record RgbState(IReadOnlyList<RgbDevice> Devices, IReadOnlyList<RgbNote> Notes, IReadOnlyList<string> Hardware);

/// <summary>
/// Finner ut hva denne PC-en har, og setter én farge på alt. For å unngå konflikt har hver enhet bare én vei:
/// kjører iCUE, går alt fra Corsair gjennom iCUE, og resten gjennom OpenRGB. Er SignalRGB åpent, settes ingen farger.
/// </summary>
public sealed class RgbControl(Action<RgbState> show)
{
    static readonly TimeSpan ScanEvery = TimeSpan.FromSeconds(10), Settle = TimeSpan.FromMilliseconds(500);

    readonly SemaphoreSlim _wake = new(0, 1);
    readonly RgbIcue _icue = new();
    readonly RgbOpen _open = new();
    List<RgbIcue.Device> _corsair = [];
    volatile bool _on, _watching, _rescan;
    volatile int _color;

    /// <summary>watching er true mens brukeren ser på listen. Ellers gjøres ingenting når styringen er av.</summary>
    public void Set(bool on, byte r, byte g, byte b, bool watching)
    {
        int color = r << 16 | g << 8 | b;
        if (on == _on && watching == _watching && color == _color) return;
        if (on != _on || watching != _watching) _rescan = true;
        (_on, _watching, _color) = (on, watching, color);
        Wake();
    }

    public void Rescan() { _rescan = true; Wake(); }

    void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    public async Task Run(CancellationToken stop)
    {
        try
        {
            int painted = -1;     // fargen som er satt på alt
            bool slowLeft = false, blocked = false;
            DateTime nextScan = default;
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (!_on && !_watching)
                {
                    Release();
                    painted = -1;
                    slowLeft = false;
                    await _wake.WaitAsync(stop);
                    continue;
                }
                if (_rescan || DateTime.UtcNow >= nextScan)
                {
                    _rescan = false;
                    try
                    {
                        var pc = RgbScan.Read();
                        if (Scan(pc)) painted = -1;
                        blocked = pc.SignalRgbRunning;
                    }
                    // Lysene er et tillegg: en uventet feil her skal ikke stoppe dem for godt. Vi prøver igjen.
                    catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
                    nextScan = DateTime.UtcNow + ScanEvery;
                }
                if (!_on || blocked)
                {
                    // Slipp Corsair-lysene, så iCUE viser sine egne farger igjen.
                    if (painted != -1) { _icue.Dispose(); _corsair = []; _rescan = _watching; }
                    painted = -1;
                    slowLeft = false;
                }
                else if (_color is var c && c != painted)
                {
                    Paint(c, slow: false);
                    painted = c;
                    slowLeft = true;
                    // Drar man i en glider, skal ikke OpenRGB få en kø av gamle farger å jobbe seg gjennom.
                    await Task.Delay(40, stop);
                }
                if (_rescan) continue;
                bool woken = await _wake.WaitAsync(slowLeft ? Settle : ScanEvery, stop);
                if (!woken && slowLeft) { Paint(painted, slow: true); slowLeft = false; }
            }
        }
        catch (OperationCanceledException) { }
        finally { Release(); }
    }

    void Release()
    {
        _icue.Dispose();
        _open.Dispose();
        _corsair = [];
    }

    void Paint(int c, bool slow)
    {
        var (r, g, b) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        if (!slow) foreach (var d in _corsair) _icue.Paint(d, r, g, b);
        foreach (var d in _open.Devices)
            if (!_skipCorsair || !IsCorsair(d)) { if (RgbOpen.IsSlow(d) == slow) _open.Paint(d, r, g, b); }
    }

    const string EmptyZone = "En kontakt står med 0 lys. Er noe koblet til den, sett antallet i OpenRGB";

    bool _skipCorsair;
    static bool IsCorsair(OpenRGB.NET.Device d) => $"{d.Vendor} {d.Name}".Contains("Corsair", StringComparison.OrdinalIgnoreCase);

    /// <summary>true når enhetene er endret, og fargen må settes på nytt.</summary>
    bool Scan(RgbPc pc)
    {
        bool fresh = false;
        RgbIcue.Link? icue = null;
        if (pc.IcueRunning)
        {
            icue = _icue.Connect();
            var now = icue == RgbIcue.Link.Connected ? _icue.Devices() : [];
            fresh = !now.Select(d => (d.Name, d.Leds)).SequenceEqual(_corsair.Select(d => (d.Name, d.Leds)));
            _corsair = now;
        }
        else { _icue.Dispose(); _corsair = []; }
        fresh |= _skipCorsair != pc.IcueRunning;
        _skipCorsair = pc.IcueRunning;

        bool server = _open.Refresh(out bool reread);
        if (reread) _open.ForgetModes();
        show(Describe(pc, icue, _corsair, server, _open.Devices));
        return fresh || reread;
    }

    public static RgbState Describe(RgbPc pc, RgbIcue.Link? icue, IReadOnlyList<RgbIcue.Device> corsair, bool server, IReadOnlyList<OpenRGB.NET.Device> open)
    {
        var devices = corsair.Select(d => new RgbDevice(d.Name, "iCUE", d.Leds == 0 ? "ingen lys" : $"{d.Leds} lys", d.Leds > 0)).ToList();
        foreach (var d in open)
        {
            bool viaIcue = pc.IcueRunning && IsCorsair(d);
            // Den samme enheten står allerede i listen fra iCUE.
            if (viaIcue && corsair.Count > 0) continue;
            devices.Add(viaIcue ? new(d.Name, "OpenRGB", "hoppes over, styres av iCUE", false)
                : RgbOpen.HasEmptyZone(d) ? new(d.Name, "OpenRGB", RgbOpen.CanPaint(d) ? $"{d.Leds.Length} lys. {EmptyZone}" : EmptyZone, RgbOpen.CanPaint(d))
                : !RgbOpen.CanPaint(d) ? new(d.Name, "OpenRGB", "kan ikke få fast farge", false)
                : new(d.Name, "OpenRGB", d.Leds.Length > 0 ? $"{d.Leds.Length} lys" : ""));
        }

        var notes = new List<RgbNote>();
        if (pc.SignalRgbRunning)
            notes.Add(new("SignalRGB er åpent og styrer de samme lysene. Lukk det helt, også ved klokka, så tar Sysblikk over.", true));

        if (pc.IcueRunning)
            switch (icue)
            {
                case RgbIcue.Link.MissingFile:
                    notes.Add(new("iCUE er funnet. For å styre Corsair-lys trengs en liten fil fra Corsair (0,3 MB). Når du henter den, godtar du vilkårene deres.", true, RgbAction.GetIcueFile, "Hent fra Corsair"));
                    break;
                case RgbIcue.Link.CannotLoad:
                    notes.Add(new("Filen fra Corsair lot seg ikke åpne. Den krever Microsoft Visual C++ 2015–2022 (x64).", true));
                    break;
                case RgbIcue.Link.Refused:
                    notes.Add(new("iCUE slipper ikke inn andre programmer. Slå på SDK i innstillingene i iCUE.", true));
                    break;
                case RgbIcue.Link.Waiting:
                    notes.Add(new("Venter på svar fra iCUE. Skjer det ingenting, sjekk at SDK er slått på i innstillingene i iCUE.", true));
                    break;
            }
        else if (pc.HasCorsair)
            notes.Add(pc.IcueInstalled ? new("Du har utstyr fra Corsair. Åpne iCUE for å styre lysene på det.")
                : new("Du har utstyr fra Corsair. Det kan styres med iCUE, eller med OpenRGB."));

        if (!server)
            notes.Add(pc switch
            {
                { OpenRgbRunning: true } => new("OpenRGB er åpent, men svarer ikke. Velg fanen «SDK Server» i OpenRGB og trykk «Start Server».", true),
                { OpenRgbExe: not null } => new("OpenRGB er installert, men ikke startet. Det trengs for hovedkort, minne, skjermkort og utstyr fra andre enn Corsair.", true, RgbAction.StartOpenRgb, "Start OpenRGB"),
                { OpenRgbInstalled: true } => new("OpenRGB er installert, men ikke startet. Åpne det, velg fanen «SDK Server» og trykk «Start Server».", true),
                _ => new("Hovedkort, minne, skjermkort og utstyr fra andre enn Corsair krever gratisprogrammet OpenRGB.", true, RgbAction.GetOpenRgb, "Last ned OpenRGB"),
            });
        else if (open.Count == 0)
            notes.Add(new("OpenRGB svarer, men har ikke funnet noe ennå. Hovedkort og minne krever at OpenRGB kjører som administrator."));
        else if (pc.IcueRunning && open.Any(IsCorsair))
            notes.Add(new("OpenRGB leter også etter Corsair-utstyr. Slå av Corsair under «Supported Devices» i innstillingene i OpenRGB, så er det bare iCUE som snakker med det."));

        if (pc.OthersRunning.Count > 0)
            notes.Add(new($"{string.Join(", ", pc.OthersRunning)} kjører også. Blinker lysene eller bytter farge, slå av lysstyringen der."));
        return new(devices, notes, pc.Hardware);
    }

    /// <summary>For å kunne spørre om hjelp: det samme som står i panelet, som ren tekst.</summary>
    public static string Report(RgbState s) => string.Join(Environment.NewLine,
    [
        $"{App.DisplayName} {Updater.Current}: RGB-sjekk",
        "", $"Kan styres ({s.Devices.Count(d => d.Ok)}):", .. Lines(s.Devices.Where(d => d.Ok)),
        "", $"Funnet, men får ikke farge ({s.Devices.Count(d => !d.Ok)}):", .. Lines(s.Devices.Where(d => !d.Ok)),
        "", "Å gjøre og vite:", .. s.Notes.Select(n => $"- {n.Text}"),
        "", "Funnet på PC-en:", .. s.Hardware.Select(h => $"- {h}"), "",
    ]);

    static IEnumerable<string> Lines(IEnumerable<RgbDevice> devices) =>
        devices.Select(d => $"- {d.Name} (via {d.Via}{(d.Note == "" ? "" : ", " + d.Note)})");

    /// <summary>--rgb-rapport: sjekk én gang og skriv til fil, uten vindu og uten å endre noen lys.</summary>
    public static void WriteReport(string file, bool getIcueFile)
    {
        if (getIcueFile) RgbIcue.Download(default).GetAwaiter().GetResult();
        RgbState? state = null;
        var once = new RgbControl(s => state = s);
        var pc = RgbScan.Read();
        try { once.Scan(pc); } finally { once.Release(); }
        string extra = getIcueFile ? $"{Environment.NewLine}Tilkobling til iCUE: {new RgbIcue().Connect()}{Environment.NewLine}" : "";
        File.WriteAllText(file, Report(state!) + extra);
    }

    public static readonly RgbState Demo = new(
        [new("Demo-tastatur", "iCUE", "110 lys"), new("Demo-vifter", "iCUE", "32 lys"), new("Demo-hovedkort", "OpenRGB", $"3 lys. {EmptyZone}"),
         new("Demo-minne", "OpenRGB", "10 lys")],
        [new("OpenRGB leter også etter Corsair-utstyr. Slå av Corsair under «Supported Devices» i innstillingene i OpenRGB, så er det bare iCUE som snakker med det.")],
        ["Hovedkort: Demo", "Skjermkort fra Demo", "USB-utstyr fra Corsair"]);
}
