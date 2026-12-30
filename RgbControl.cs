namespace Puls;

public enum RgbAction { None, GetIcueFile, StartOpenRgb, GetOpenRgb }

/// <summary>Et råd til brukeren. Warn betyr at noe hindrer lysene i å virke som de skal.</summary>
public record RgbNote(string Text, bool Warn = false, RgbAction Action = RgbAction.None, string ActionText = "");
/// <summary>En del av en enhet, for eksempel en kontakt. MaxLeds er 0 når antall lys er fast.</summary>
public record RgbPart(string Key, string Name, int Leds, int Zone, int MaxLeds = 0);
public record RgbDevice(string Key, string Name, string Via, string Note = "", bool Ok = true, IReadOnlyList<RgbPart>? Parts = null);
/// <summary>Fargene som 0xRRGGBB. En del uten egen farge følger enheten, og enheten følger fellesfargen.</summary>
public record RgbColors(int? Common, IReadOnlyDictionary<string, int> Own)
{
    public int? Of(string device, string? part = null) =>
        part is not null && Own.TryGetValue(part, out int p) ? p : Own.TryGetValue(device, out int d) ? d : Common;
    public bool Same(RgbColors o) => Common == o.Common && Own.Count == o.Own.Count && Own.All(c => o.Own.TryGetValue(c.Key, out int v) && v == c.Value);
}
public record RgbState(IReadOnlyList<RgbDevice> Devices, IReadOnlyList<RgbNote> Notes, IReadOnlyList<string> Hardware);

/// <summary>
/// Finner ut hva denne PC-en har, og setter farge på lysene, felles eller for hver del. For å unngå konflikt har hver enhet bare én vei:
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
    volatile RgbColors _colors = new(null, new Dictionary<string, int>());
    volatile bool _letGo;
    readonly System.Collections.Concurrent.ConcurrentQueue<(string Device, int Zone, int Leds)> _resize = new();
    readonly Dictionary<string, int?> _slowDone = [];

    /// <summary>watching er true mens brukeren ser på listen. Ellers gjøres ingenting når styringen er av.</summary>
    public void Set(bool on, RgbColors colors, bool watching)
    {
        bool same = colors.Same(_colors);
        if (on == _on && watching == _watching && same) return;
        if (on != _on || watching != _watching) _rescan = true;
        // Lys som ikke lenger skal ha farge fra oss, får tilbake den iCUE har valgt.
        if (colors.Common is null && _colors.Own.Keys.Any(k => !colors.Own.ContainsKey(k))) _letGo = true;
        (_on, _watching) = (on, watching);
        if (!same) _colors = colors;
        Wake();
    }

    public void Rescan() { _rescan = true; Wake(); }

    /// <summary>Sier hvor mange lys som er koblet til en kontakt.</summary>
    public void Resize(string device, int zone, int leds) { _resize.Enqueue((device, zone, leds)); Rescan(); }

    void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    public async Task Run(CancellationToken stop)
    {
        try
        {
            RgbColors? painted = null; // det som er satt på lysene nå
            bool slowLeft = false, blocked = false;
            DateTime nextScan = default;
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (!_on && !_watching)
                {
                    Release();
                    painted = null;
                    slowLeft = false;
                    await _wake.WaitAsync(stop);
                    continue;
                }
                if (_letGo) { _letGo = false; _icue.Dispose(); _corsair = []; _rescan = true; painted = null; }
                if (_rescan || DateTime.UtcNow >= nextScan)
                {
                    _rescan = false;
                    try
                    {
                        var pc = RgbScan.Read();
                        while (_resize.TryDequeue(out var r))
                            if (_open.Devices.Index().FirstOrDefault(d => OpenKey(_open.Devices, d.Index) == r.Device).Item is { } target)
                                _open.Resize(target.Index, r.Zone, r.Leds);
                        if (Scan(pc)) { painted = null; _slowDone.Clear(); }
                        blocked = pc.SignalRgbRunning;
                    }
                    // Lysene er et tillegg: en uventet feil her skal ikke stoppe dem for godt. Vi prøver igjen.
                    catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
                    nextScan = DateTime.UtcNow + ScanEvery;
                }
                if (!_on || blocked)
                {
                    // Slipp Corsair-lysene, så iCUE viser sine egne farger igjen.
                    if (painted is not null) { _icue.Dispose(); _corsair = []; _rescan = _watching; }
                    painted = null;
                    _slowDone.Clear();
                    slowLeft = false;
                }
                else if (_colors is var c && c != painted)
                {
                    Paint(c, slow: false);
                    painted = c;
                    slowLeft = true;
                    // Drar man i en glider, skal ikke OpenRGB få en kø av gamle farger å jobbe seg gjennom.
                    await Task.Delay(40, stop);
                }
                if (_rescan) continue;
                bool woken = await _wake.WaitAsync(slowLeft ? Settle : ScanEvery, stop);
                if (!woken && slowLeft) { Paint(painted!, slow: true); slowLeft = false; }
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

    void Paint(RgbColors c, bool slow)
    {
        if (!slow)
            for (int i = 0; i < _corsair.Count; i++)
            {
                string key = IcueKey(_corsair, i);
                _icue.Paint(_corsair[i], led => c.Of(key, IcuePart(key, RgbIcue.Group(led))));
            }
        var open = _open.Devices;
        for (int i = 0; i < open.Length; i++)
        {
            var d = open[i];
            if ((_skipCorsair && IsCorsair(d)) || RgbOpen.IsSlow(d) != slow) continue;
            string key = OpenKey(open, i);
            // Enheter med minne som slites, skrives bare når deres egen farge er endret.
            int? now = RgbOpen.HasOneColor(d) ? c.Of(key) : d.Zones.Aggregate(17, (h, z) => HashCode.Combine(h, c.Of(key, OpenPart(key, z))));
            if (slow && _slowDone.TryGetValue(key, out var done) && done == now) continue;
            if (_open.Paint(d, z => c.Of(key, z is null ? null : OpenPart(key, z))) && slow) _slowDone[key] = now;
        }
    }

    // Nøklene lagres i innstillingene. To like enheter, som to minnebrikker, skilles med et nummer.
    static string OpenKey(IReadOnlyList<OpenRGB.NET.Device> all, int i) => $"OpenRGB/{all[i].Name}/{all.Take(i).Count(d => d.Name == all[i].Name) + 1}";
    static string OpenPart(string device, OpenRGB.NET.Zone z) => $"{device}/{z.Index} {z.Name}";
    static string IcueKey(IReadOnlyList<RgbIcue.Device> all, int i) => $"iCUE/{all[i].Name}/{all.Take(i).Count(d => d.Name == all[i].Name) + 1}";
    static string IcuePart(string device, int group) => $"{device}/{group}";

    static string Numbered(string name, IEnumerable<string> all, string key) => all.Count(n => n == name) > 1 ? $"{name} ({key[(key.LastIndexOf('/') + 1)..]})" : name;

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
            fresh = !now.Select(d => (d.Name, d.Leds.Length)).SequenceEqual(_corsair.Select(d => (d.Name, d.Leds.Length)));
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
        var devices = corsair.Select((d, i) =>
        {
            string key = IcueKey(corsair, i);
            var parts = d.Leds.GroupBy(RgbIcue.Group).Select(g => new RgbPart(IcuePart(key, g.Key), RgbIcue.GroupName(g.Key), g.Count(), g.Key)).ToList();
            return new RgbDevice(key, Numbered(d.Name, corsair.Select(c => c.Name), key), "iCUE",
                d.Leds.Length == 0 ? "ingen lys" : $"{d.Leds.Length} lys", d.Leds.Length > 0, parts.Count > 1 ? parts : null);
        }).ToList();
        for (int i = 0; i < open.Count; i++)
        {
            var d = open[i];
            bool viaIcue = pc.IcueRunning && IsCorsair(d);
            // Den samme enheten står allerede i listen fra iCUE.
            if (viaIcue && corsair.Count > 0) continue;
            string key = OpenKey(open, i), name = Numbered(d.Name, open.Select(o => o.Name), key);
            if (viaIcue) { devices.Add(new(key, name, "OpenRGB", "hoppes over, styres av iCUE", false)); continue; }
            var parts = RgbOpen.HasOneColor(d) ? [] : d.Zones.Where(z => z.LedCount > 0 || RgbOpen.IsConnector(z))
                .Select(z => new RgbPart(OpenPart(key, z), z.Name, (int)z.LedCount, z.Index, RgbOpen.IsConnector(z) ? (int)z.LedsMax : 0)).ToList();
            bool ok = RgbOpen.CanPaint(d), connector = parts.Any(p => p.MaxLeds > 0);
            devices.Add(new(key, name, "OpenRGB",
                ok ? (d.Leds.Length > 0 ? $"{d.Leds.Length} lys" : "") : connector ? "antall lys er ikke satt" : "kan ikke få fast farge",
                ok, parts.Count > 1 || connector ? parts : null));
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

        if (devices.Any(d => d.Parts?.Any(p => p is { MaxLeds: > 0, Leds: 0 }) == true))
            notes.Add(new("Noen kontakter står med 0 lys. Er det koblet vifter eller lyslister til dem, velg antallet i listen under. Vet du det ikke, trykk «Høyeste»."));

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
        devices.SelectMany(d => (d.Parts ?? []).Select(p => $"  - {p.Name}: {p.Leds} lys{(p.MaxLeds > 0 ? $", kan ha opptil {p.MaxLeds}" : "")}")
            .Prepend($"- {d.Name} (via {d.Via}{(d.Note == "" ? "" : ", " + d.Note)})"));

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
        [new("k", "Demo-tastatur", "iCUE", "110 lys"),
         new("v", "Demo-vifter", "iCUE", "32 lys", true, [new("v/11", "Kanal 1", 16, 11), new("v/12", "Kanal 2", 16, 12)]),
         new("h", "Demo-hovedkort", "OpenRGB", "3 lys", true, [new("h/0", "Hovedkort", 3, 0), new("h/1", "Kontakt 1", 0, 1, 120)]),
         new("m1", "Demo-minne (1)", "OpenRGB", "8 lys"), new("m2", "Demo-minne (2)", "OpenRGB", "8 lys")],
        [new("Noen kontakter står med 0 lys. Er det koblet vifter eller lyslister til dem, velg antallet i listen under. Vet du det ikke, trykk «Høyeste».")],
        ["Hovedkort: Demo", "Skjermkort fra Demo", "USB-utstyr fra Corsair"]);
}
