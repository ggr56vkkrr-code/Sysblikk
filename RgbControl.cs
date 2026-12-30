namespace Puls;

public enum RgbAction { None, GetIcueFile, StartIcue, StartOpenRgb, SetUp, CleanUp, UndoCleanUp }

/// <summary>Et råd til brukeren. Warn betyr at noe hindrer lysene i å virke som de skal.</summary>
public record RgbNote(string Text, bool Warn = false, RgbAction Action = RgbAction.None, string ActionText = "");
/// <summary>En del av en enhet, for eksempel en kontakt. MaxLeds er 0 når antall lys er fast.</summary>
public record RgbPart(string Key, string Name, int Leds, int Zone, int MaxLeds = 0);
public record RgbDevice(string Key, string Name, string Via, string Note = "", bool Ok = true, IReadOnlyList<RgbPart>? Parts = null, string Detail = "");
/// <summary>Fargene som 0xRRGGBB. En del uten egen farge følger enheten, og enheten følger fellesfargen.</summary>
public record RgbColors(int? Common, IReadOnlyDictionary<string, int> Own)
{
    public int? Of(string device, string? part = null) =>
        part is not null && Own.TryGetValue(part, out int p) ? p : Own.TryGetValue(device, out int d) ? d : Common;
    public bool Same(RgbColors o) => Common == o.Common && Own.Count == o.Own.Count && Own.All(c => o.Own.TryGetValue(c.Key, out int v) && v == c.Value);
}
/// <summary>Autostart er null når valget om å starte OpenRGB sammen med Windows ikke gjelder.</summary>
public record RgbState(IReadOnlyList<RgbDevice> Devices, IReadOnlyList<RgbNote> Notes, IReadOnlyList<string> Hardware, bool? Autostart = null, string Details = "");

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
    volatile bool _on, _watching, _rescan, _detect;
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

    /// <summary>detect ber også OpenRGB lete på nytt, for eksempel når noe er koblet til eller et annet program slapp det.</summary>
    public void Rescan(bool detect = false) { if (detect) _detect = true; _rescan = true; Wake(); }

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
                        if (blocked && !pc.SignalRgbRunning) _detect = true; // SignalRGB kan ha holdt på noe OpenRGB ikke fant
                        TryDetect(pc);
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

    static readonly TimeSpan DetectPause = TimeSpan.FromSeconds(60);
    DateTime _serverSince; // når OpenRGB svarte første gang
    Task? _detecting;
    bool _doublesTried, _startTried;

    /// <summary>Aldri to letinger på en gang, og ikke mens OpenRGB nettopp har startet og leter av seg selv.</summary>
    void TryDetect(RgbPc pc)
    {
        if (!_detect || pc.SignalRgbRunning || _detecting is { IsCompleted: false }) return;
        if (_serverSince == default || DateTime.UtcNow < _serverSince + DetectPause) return; // prøves igjen ved neste sjekk
        _detect = false;
        _detecting = Task.Run(RgbOpenSettings.Detect);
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
                // iCUE viser også noen hovedkort. Da får det samme farge der som i OpenRGB, så de to ikke skriver hver sin.
                if (Twin(_corsair[i], _open.Devices) is >= 0 and var t)
                {
                    var board = _open.Devices[t];
                    string boardKey = OpenKey(_open.Devices, t);
                    var zone = board.Zones.FirstOrDefault(z => !RgbOpen.IsConnector(z));
                    _icue.Paint(_corsair[i], _ => c.Of(boardKey, zone is null ? null : OpenPart(boardKey, zone)));
                    continue;
                }
                _icue.Paint(_corsair[i], p => c.Of(key, $"{key}/{p.Key}"));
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

    /// <summary>Plassen i listen fra OpenRGB til hovedkortet som iCUE også viser, ellers -1.</summary>
    static int Twin(RgbIcue.Device d, IReadOnlyList<OpenRGB.NET.Device> open) =>
        !d.Name.Contains("MOTHERBOARD", StringComparison.OrdinalIgnoreCase) ? -1
            : open.Index().Where(o => o.Item.Type == OpenRGB.NET.DeviceType.Motherboard && RgbOpen.CanPaint(o.Item)).Select(o => o.Index).DefaultIfEmpty(-1).First();

    static string Numbered(string name, IEnumerable<string> all, string key) => all.Count(n => n == name) > 1 ? $"{name} ({key[(key.LastIndexOf('/') + 1)..]})" : name;

    /// <summary>Hjelper ikke en omstart, foreslås den ikke igjen.</summary>
    public static volatile bool RestartTried;

    bool _skipCorsair;
    static bool IsCorsair(OpenRGB.NET.Device d) => $"{d.Vendor} {d.Name}".Contains("Corsair", StringComparison.OrdinalIgnoreCase);

    /// <summary>true når enhetene er endret, og fargen må settes på nytt.</summary>
    bool Scan(RgbPc pc, bool start = true)
    {
        bool fresh = false;
        RgbIcue.Link? icue = null;
        if (pc.IcueRunning)
        {
            icue = _icue.Connect();
            var now = icue == RgbIcue.Link.Connected ? _icue.Devices() : [];
            static IEnumerable<string> Look(List<RgbIcue.Device> all) => all.Select(d => d.Name + string.Concat(d.Parts.Select(p => $"/{p.Key} {p.Leds.Length}")));
            fresh = !Look(now).SequenceEqual(Look(_corsair));
            _corsair = now;
        }
        else { _icue.Dispose(); _corsair = []; }
        fresh |= _skipCorsair != pc.IcueRunning;
        _skipCorsair = pc.IcueRunning;

        // Brukeren har bedt om at OpenRGB skal starte med Windows. Gjorde det ikke det, starter vi det én gang.
        if (pc is { OpenRgbAutostart: true, OpenRgbRunning: false, SignalRgbRunning: false } && !_startTried && start) { _startTried = true; RgbSetup.StartFromTask(); }

        bool server = _open.Refresh(out bool reread);
        if (reread) _open.ForgetModes();
        if (!server) { _serverSince = default; _doublesTried = false; _detect = false; }
        else if (_serverSince == default) _serverSince = DateTime.UtcNow;
        if (server && _open.HasDoubles && !_doublesTried) _doublesTried = _detect = true;
        show(Describe(pc, icue, _corsair, server, _open.Devices, server ? _open.Info : null));
        return fresh || reread;
    }

    public static RgbState Describe(RgbPc pc, RgbIcue.Link? icue, IReadOnlyList<RgbIcue.Device> corsair, bool server, IReadOnlyList<OpenRGB.NET.Device> open, RgbOpenSettings.Info? info = null)
    {
        var devices = corsair.Index().Where(c => Twin(c.Item, open) < 0).Select(c =>
        {
            var (i, d) = c;
            string key = IcueKey(corsair, i);
            var parts = d.Parts.Select(p => new RgbPart($"{key}/{p.Key}", p.Name, p.Leds.Length, 0)).ToList();
            return new RgbDevice(key, Numbered(d.Name, corsair.Select(c => c.Name), key), "iCUE",
                d.Leds.Length == 0 ? "har ingen lys å styre" : $"{d.Leds.Length} lys", d.Leds.Length > 0, parts.Count > 1 ? parts : null, d.Detail);
        }).ToList();
        for (int i = 0; i < open.Count; i++)
        {
            var d = open[i];
            bool viaIcue = pc.IcueRunning && IsCorsair(d);
            // Den samme enheten står allerede i listen fra iCUE.
            if (viaIcue && corsair.Count > 0) continue;
            string key = OpenKey(open, i), name = Numbered(d.Name, open.Select(o => o.Name), key);
            if (string.IsNullOrWhiteSpace(d.Name)) name = $"{Kind(d.Type)} uten navn";
            if (viaIcue) { devices.Add(new(key, name, "OpenRGB", "hoppes over, styres av iCUE", false)); continue; }
            var parts = RgbOpen.HasOneColor(d) ? [] : d.Zones.Where(z => z.LedCount > 0 || RgbOpen.IsConnector(z))
                .Select(z => new RgbPart(OpenPart(key, z), z.Name, (int)z.LedCount, z.Index, RgbOpen.IsConnector(z) ? (int)z.LedsMax : 0)).ToList();
            bool ok = RgbOpen.CanPaint(d), connector = parts.Any(p => p.MaxLeds > 0);
            devices.Add(new(key, name, "OpenRGB",
                ok ? (d.Leds.Length > 0 ? $"{d.Leds.Length} lys" : "") : connector ? "antall lys er ikke satt" : d.Leds.Length == 0 ? "OpenRGB fant ingen lys på den" : "kan ikke få fast farge",
                ok, parts.Count > 1 || connector ? parts : null));
        }

        var notes = new List<RgbNote>();
        bool corsairTwice = pc.IcueRunning && info?.Corsair.Count > 0 && open.Any(IsCorsair), ours = server && pc.OpenRgbExe is not null;
        var fix = new List<string>();
        if (pc.SignalRgbRunning) fix.Add("lukke SignalRGB, som styrer de samme lysene");
        if (pc.Cleanup.SignalService || pc.Cleanup.SignalStartup) fix.Add("hindre at SignalRGB starter sammen med Windows");
        if (pc.Cleanup.AuraService) fix.Add("slå av lystjenesten til Armoury Crate (vifter og andre innstillinger røres ikke)");
        if (corsairTwice) fix.Add("la iCUE være alene om Corsair-utstyret, i stedet for at OpenRGB også leter etter det");
        if (ours && !pc.HasDriver) fix.Add("installere driveren PawnIO, som trengs for lys på minne");
        if (ours && pc.OpenRgbElevated == false) fix.Add("starte OpenRGB på nytt som administrator, så det når minnet");
        else if (ours && pc.HasDriver && info is { HasMemoryBus: false } && !RestartTried) fix.Add("starte OpenRGB på nytt, fordi det ikke får kontakt med minnet");
        if (fix.Count > 0)
            notes.Add(new($"Noe kan forstyrre lysene. Sysblikk kan ordne det:\n• {string.Join("\n• ", fix)}\nIngen programmer blir avinstallert, og det som slås av, kan slås på igjen.", true, RgbAction.CleanUp, "Rydd opp"));

        // Mangler både OpenRGB og filen fra Corsair, ordnes begge med ett trykk.
        bool setUp = !server && pc is { OpenRgbRunning: false, OpenRgbInstalled: false }, both = setUp && icue == RgbIcue.Link.MissingFile;

        if (pc.IcueRunning && !both)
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
        else if (!pc.IcueRunning && pc.HasCorsair)
            notes.Add(pc.IcueInstalled ? new("Du har utstyr fra Corsair. iCUE må være åpent for at Sysblikk skal styre lysene på det.", true, pc.IcueExe is null ? RgbAction.None : RgbAction.StartIcue, "Åpne iCUE")
                : new("Du har utstyr fra Corsair. Det kan styres med iCUE, eller med OpenRGB."));

        if (!server)
            notes.Add(pc switch
            {
                { OpenRgbRunning: true } => new("OpenRGB er åpent, men svarer ikke. Velg fanen «SDK Server» i OpenRGB og trykk «Start Server».", true),
                { OpenRgbExe: not null } => new("OpenRGB er installert, men ikke startet. Det trengs for hovedkort, minne, skjermkort og utstyr fra andre enn Corsair.", true, pc.OpenRgbAutostart || pc.OpenRgbOwnAutostart ? RgbAction.StartOpenRgb : RgbAction.SetUp,
                    pc.OpenRgbAutostart || pc.OpenRgbOwnAutostart ? "Start OpenRGB" : "Start nå og sammen med Windows"),
                { OpenRgbInstalled: true } => new("OpenRGB er installert, men ikke startet. Åpne det, velg fanen «SDK Server» og trykk «Start Server».", true),
                _ => new("Hovedkort, minne, skjermkort og utstyr fra andre enn Corsair krever gratisprogrammet OpenRGB. Sysblikk kan hente det (22 MB), installere det og la det starte sammen med Windows. Driveren PawnIO og Microsoft Visual C++ tas med hvis de mangler."
                    + (both ? " For Corsair hentes også en liten fil fra dem, og da godtar du vilkårene deres." : "") + " Windows spør om lov én gang.",
                    true, RgbAction.SetUp, both ? "Sett opp lysene" : "Installer OpenRGB"),
            });
        else if (open.Count == 0)
            notes.Add(new("OpenRGB svarer, men har ikke funnet noe ennå." + (pc.OpenRgbElevated == true ? "" : " Hovedkort og minne krever at OpenRGB kjører som administrator.")));
        else if (info is null && pc.IcueRunning && open.Any(IsCorsair))
            notes.Add(new("OpenRGB leter også etter Corsair-utstyr. Slå av Corsair under «Supported Devices» i innstillingene i OpenRGB, så er det bare iCUE som snakker med det."));

        if (devices.Any(d => d.Parts?.Any(p => p is { MaxLeds: > 0, Leds: 0 }) == true))
            notes.Add(new("Noen kontakter står med 0 lys. Er det koblet vifter eller lyslister til dem, velg antallet i listen under. Vet du det ikke, trykk «Høyeste»."));

        if (pc.OthersRunning.Count > 0)
            notes.Add(new($"{string.Join(", ", pc.OthersRunning)} kjører også. Blinker lysene eller bytter farge, slå av lysstyringen der."));
        if (pc.Cleanup.CanUndo || RgbOpenSettings.CorsairIsOff)
            notes.Add(new("Sysblikk har slått av lysstyring i andre programmer. Skal du bruke dem igjen, kan du slå den på.", false, RgbAction.UndoCleanUp, "Slå på igjen"));

        static string YesNo(bool? b) => b switch { true => "ja", false => "nei", _ => "vet ikke" };
        string details = pc.OpenRgbExe is null && !server ? "" : $"OpenRGB kjører: {YesNo(pc.OpenRgbRunning)}. Starter med Windows: {(pc.OpenRgbAutostart ? "ja" + (pc.OpenRgbRunning ? "" : $" (sist {RgbSetup.LastStart()})") : pc.OpenRgbOwnAutostart ? "ja, gjennom OpenRGB" : "nei")}. OpenRGB som administrator: {YesNo(pc.OpenRgbElevated)}. PawnIO: {YesNo(pc.HasDriver)}{(pc.HasDriver && !RgbSetup.DriverRuns() ? ", men ikke startet" : "")}. Kontakt med minne og kort: "
            + (info is null ? "vet ikke" : info.Buses.Count == 0 ? "ingen" : string.Join(", ", info.Buses)) + "."
            + string.Concat(RgbOpenSettings.Log().Select(l => $"{Environment.NewLine}- {l}"));
        return new(devices, notes, pc.Hardware, pc.OpenRgbExe is null || (pc.OpenRgbOwnAutostart && !pc.OpenRgbAutostart) ? null : pc.OpenRgbAutostart, details);
    }

    static string Kind(OpenRGB.NET.DeviceType type) => type switch
    {
        OpenRGB.NET.DeviceType.Motherboard => "Hovedkort", OpenRGB.NET.DeviceType.Dram => "Minne", OpenRGB.NET.DeviceType.Gpu => "Skjermkort",
        OpenRGB.NET.DeviceType.Cooler => "Kjøler", OpenRGB.NET.DeviceType.Keyboard => "Tastatur", OpenRGB.NET.DeviceType.Mouse => "Mus", _ => "Enhet",
    };

    /// <summary>For å kunne spørre om hjelp: det samme som står i panelet, som ren tekst.</summary>
    public static string Report(RgbState s) => string.Join(Environment.NewLine,
    [
        $"{App.DisplayName} {Updater.Current}: RGB-sjekk",
        "", $"Kan styres ({s.Devices.Count(d => d.Ok)}):", .. Lines(s.Devices.Where(d => d.Ok)),
        "", $"Funnet, men får ikke farge ({s.Devices.Count(d => !d.Ok)}):", .. Lines(s.Devices.Where(d => !d.Ok)),
        "", "Å gjøre og vite:", .. s.Notes.Select(n => $"- {n.Text}"),
        "", "Funnet på PC-en:", .. s.Hardware.Select(h => $"- {h}"), "", s.Details,
    ]);

    static IEnumerable<string> Lines(IEnumerable<RgbDevice> devices) =>
        devices.SelectMany(d => (d.Parts ?? []).Select(p => $"  - {p.Name}: {p.Leds} lys{(p.MaxLeds > 0 ? $", kan ha opptil {p.MaxLeds}" : "")}")
            .Prepend($"- {d.Name} (via {d.Via}{(d.Note == "" ? "" : ", " + d.Note)})")
            .Concat(d.Detail == "" ? [] : [$"  Fra iCUE: {d.Detail}"]));

    /// <summary>--rgb-rapport: sjekk én gang og skriv til fil, uten vindu og uten å endre noen lys.</summary>
    public static void WriteReport(string file, bool getIcueFile)
    {
        if (getIcueFile) RgbIcue.Download(default).GetAwaiter().GetResult();
        RgbState? state = null;
        var once = new RgbControl(s => state = s);
        var pc = RgbScan.Read();
        try { once.Scan(pc, start: false); } finally { once.Release(); }
        string extra = getIcueFile ? $"{Environment.NewLine}Tilkobling til iCUE: {new RgbIcue().Connect()}{Environment.NewLine}" : "";
        File.WriteAllText(file, Report(state!) + extra);
    }

    public static readonly RgbState Demo = new(
        [new("k", "Demo-tastatur", "iCUE", "110 lys"),
         new("v", "Demo-vifter", "iCUE", "32 lys", true, [new("v/1", "Vifte 1", 16, 0), new("v/2", "Vifte 2", 16, 0)]),
         new("h", "Demo-hovedkort", "OpenRGB", "3 lys", true, [new("h/0", "Hovedkort", 3, 0), new("h/1", "Kontakt 1", 0, 1, 120)]),
         new("m1", "Demo-minne (1)", "OpenRGB", "8 lys"), new("m2", "Demo-minne (2)", "OpenRGB", "8 lys")],
        [new("Noen kontakter står med 0 lys. Er det koblet vifter eller lyslister til dem, velg antallet i listen under. Vet du det ikke, trykk «Høyeste».")],
        ["Hovedkort: Demo", "Skjermkort fra Demo", "USB-utstyr fra Corsair"], true);
}
