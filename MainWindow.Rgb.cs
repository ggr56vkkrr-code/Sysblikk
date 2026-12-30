using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
namespace Puls;

/// <summary>Panelet «RGB-lys»: felles eller egne farger på utstyret, og en liste over hva som ble funnet på PC-en.</summary>
public partial class MainWindow
{
    static readonly (string Name, string Hex)[] RgbPresets =
    [
        ("Hvit", "#ffffff"), ("Rød", "#ff0000"), ("Oransje", "#ff5000"), ("Gul", "#ffc800"), ("Grønn", "#00ff00"),
        ("Turkis", "#00ffc8"), ("Blå", "#0000ff"), ("Lilla", "#7800ff"), ("Rosa", "#ff0078"), ("Av", "#000000"),
    ];

    RgbControl? _rgb;
    RgbState? _rgbState;

    void InitRgb()
    {
        BuildRgbPicker();
        RgbCommon.Child = RgbRow("", "Felles farge", "for alt som ikke har sin egen");
        RgbBox.IsCheckedChanged += (_, _) => Change(() =>
        {
            _set.RgbOn = RgbBox.IsChecked == true;
            if (_set.RgbOn && _set.RgbParts.Count == 0) _set.RgbColor ??= "#ffffff";
        });
        OpenRgb.Click += (_, _) => TogglePanel(RgbPanel, !RgbPanel.IsVisible);
        CloseRgb.Click += (_, _) => TogglePanel(RgbPanel, false);
        RgbRescan.Click += (_, _) => { RgbWorking.Text = "Sjekker …"; _rgb?.Rescan(detect: true); };
        RgbAutostart.IsCheckedChanged += (_, _) => { if (!_showingAutostart) _ = SetAutostart(RgbAutostart.IsChecked == true); };
        RgbCopy.Click += async (_, _) =>
        {
            if (_rgbState is null || Clipboard is not { } c) return;
            await c.SetTextAsync(RgbControl.Report(_rgbState));
            RgbWorking.Text = "Rapporten er kopiert";
        };
        if (Program.Demo) { ShowRgb(RgbControl.Demo); return; }
        _rgb = new(s => Dispatcher.UIThread.Post(() => ShowRgb(s)));
        Opened += (_, _) => _ = Task.Run(() => _rgb.Run(_stop.Token));
    }

    // Alle fargerutene deler én velger, som åpnes ved siden av den man trykker på.
    readonly Flyout _picker = new() { Placement = PlacementMode.LeftEdgeAlignedTop };
    readonly ColorSlider[] _sliders = [Slider(ColorComponent.Component1, "Farge"), Slider(ColorComponent.Component2, "Styrke i fargen"), Slider(ColorComponent.Component3, "Lysstyrke")];
    readonly Button _useCommon = new() { Content = "Bruk felles farge", FontSize = 12, Margin = new(0, 12, 0, 0) };
    readonly Dictionary<string, Button> _chips = [];
    string _picking = ""; // nøkkelen til enheten eller delen, tom for fellesfargen
    bool _showingColor;

    static ColorSlider Slider(ColorComponent part, string name)
    {
        var s = new ColorSlider { ColorModel = ColorModel.Hsva, ColorComponent = part };
        AutomationProperties.SetName(s, name);
        return s;
    }

    void BuildRgbPicker()
    {
        var swatches = new WrapPanel { Margin = new(0, 0, -8, 0) };
        foreach (var (name, hex) in RgbPresets)
        {
            var b = new Button { Classes = { "color" }, Background = new SolidColorBrush(Color.Parse(hex)) };
            ToolTip.SetTip(b, name);
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { SetRgbColor(hex); ShowRgbColor(Color.Parse(hex).ToHsv()); };
            swatches.Children.Add(b);
        }
        var box = new StackPanel { Width = 250, Children = { swatches } };
        foreach (var slider in _sliders)
        {
            box.Children.Add(new TextBlock { Classes = { "section" }, Text = AutomationProperties.GetName(slider) });
            box.Children.Add(slider);
            slider.ColorChanged += (_, _) =>
            {
                if (_showingColor) return;
                var hsv = slider.HsvColor;
                SetRgbColor(Hex(hsv.ToRgb()));
                ShowRgbColor(hsv);
            };
        }
        box.Children.Add(_useCommon);
        _useCommon.Click += (_, _) => { Change(() => _set.RgbParts.Remove(_picking)); _picker.Hide(); };
        _picker.Content = box;
    }

    void SetRgbColor(string hex) => Change(() =>
    {
        if (_picking == "") _set.RgbColor = hex; else _set.RgbParts[_picking] = hex;
        _set.RgbOn = true;
        _useCommon.IsVisible = _picking != "";
    });

    /// <summary>Tar HSV, ikke RGB: ellers mister glideren for farge plassen sin når lysene er hvite eller av.</summary>
    void ShowRgbColor(HsvColor hsv)
    {
        _showingColor = true;
        foreach (var slider in _sliders) slider.HsvColor = hsv;
        _showingColor = false;
    }

    static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    /// <summary>Fargen som gjelder nå: egen, ellers enhetens, ellers den felles. null når ingen er valgt.</summary>
    string? RgbColorOf(string key, string? device) =>
        _set.RgbParts.GetValueOrDefault(key) ?? (device is null ? null : _set.RgbParts.GetValueOrDefault(device)) ?? _set.RgbColor;

    /// <summary>En linje med navn og en rute som viser fargen og åpner velgeren.</summary>
    Grid RgbRow(string key, string name, string note, string? device = null, bool enabled = true)
    {
        var chip = new Button { Classes = { "color" }, Margin = new(8, 0, 0, 0), Tag = device, IsEnabled = enabled, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        ToolTip.SetTip(chip, "Velg farge");
        AutomationProperties.SetName(chip, $"Velg farge: {name}");
        chip.Click += (_, _) =>
        {
            _picking = key;
            _useCommon.IsVisible = _set.RgbParts.ContainsKey(key);
            _useCommon.Content = device is null ? "Bruk felles farge" : "Bruk samme farge som enheten";
            ShowRgbColor(Color.Parse(RgbColorOf(key, device) ?? "#ffffff").ToHsv());
            _picker.ShowAt(chip);
        };
        _chips[key] = chip;
        var text = new StackPanel
        {
            Opacity = enabled ? 1 : 0.7, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = name, FontSize = 13, FontWeight = device is null ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Classes = { "sub" }, Text = note, TextWrapping = TextWrapping.Wrap },
            },
        };
        Grid.SetColumn(chip, 1);
        return new Grid { ColumnDefinitions = new("*,Auto"), Children = { text, chip } };
    }

    /// <summary>Valg av antall lys på en kontakt. OpenRGB kan ikke finne det ut selv.</summary>
    StackPanel RgbLedCount(RgbDevice d, RgbPart p)
    {
        var count = new NumericUpDown { Minimum = 0, Maximum = p.MaxLeds, Value = p.Leds, Increment = 1, FormatString = "0", FontSize = 12, Width = 104, ShowButtonSpinner = true };
        AutomationProperties.SetName(count, $"Antall lys: {p.Name}");
        var set = new Button { Content = "Sett", FontSize = 12 };
        var most = new Button { Content = "Høyeste", FontSize = 12 };
        ToolTip.SetTip(most, $"{p.MaxLeds} lys. For mange gjør ikke noe når alle på kontakten skal ha samme farge.");
        void Send(int n) { RgbWorking.Text = $"Setter {p.Name} til {n} lys …"; _rgb?.Resize(d.Key, p.Zone, n); }
        set.Click += (_, _) => Send((int)(count.Value ?? 0));
        most.Click += (_, _) => Send(p.MaxLeds);
        return new() { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Margin = new(0, 4, 0, 4), Children = { count, set, most } };
    }

    void FillRgb() => RgbBox.IsChecked = _set.RgbOn;

    void ApplyRgb()
    {
        if (RgbBox.IsChecked != _set.RgbOn)
        {
            bool before = _loading;
            _loading = true;
            RgbBox.IsChecked = _set.RgbOn;
            _loading = before;
        }
        foreach (var (key, chip) in _chips)
        {
            var hex = RgbColorOf(key, chip.Tag as string);
            chip.Background = hex is null ? Brushes.Transparent : new SolidColorBrush(Color.Parse(hex));
            chip.Content = hex is null ? "–" : null;
            chip.Opacity = !chip.IsEnabled ? 0.3 : key == "" || _set.RgbParts.ContainsKey(key) ? 1 : 0.45; // svakere når fargen er arvet
        }
        static int Rgb(string hex) => (int)(Color.Parse(hex).ToUInt32() & 0xffffff);
        _rgb?.Set(_set.RgbOn, new(_set.RgbColor is { } c ? Rgb(c) : null, _set.RgbParts.ToDictionary(p => p.Key, p => Rgb(p.Value))), RgbPanel.IsVisible);
    }

    void ShowRgb(RgbState s)
    {
        // Listen bygges bare på nytt når noe er endret, så den ikke hopper mens man leser.
        if (!_settingUp && DateTime.UtcNow >= _keepText) RgbWorking.Text = "";
        if (_rgbState is { } old && RgbControl.Report(old) == RgbControl.Report(s) && old.Autostart == s.Autostart) return;
        _rgbState = s;
        _picker.Hide(); // rutene lages på nytt
        int ok = s.Devices.Count(d => d.Ok);
        RgbCount.Text = s.Devices.Count == 0 ? "Fant ingen lys å styre ennå" : ok == 1 ? "1 enhet kan styres" : $"{ok} enheter kan styres";

        ShowAutostart(s.Autostart);
        RgbNotes.Children.Clear();
        foreach (var n in s.Notes)
        {
            var text = new TextBlock { Text = n.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var box = new StackPanel { Spacing = 8, Children = { text } };
            if (n.Action != RgbAction.None)
            {
                var b = new Button { Content = n.ActionText, FontSize = 12 };
                b.Click += (_, _) => _ = RunRgb(n.Action, b);
                box.Children.Add(b);
            }
            var note = new Border { Child = box, Padding = new(10, 0, 0, 0), BorderThickness = new(3, 0, 0, 0) };
            note[!Border.BorderBrushProperty] = new DynamicResourceExtension(n.Warn ? "Warn" : "Ink2");
            RgbNotes.Children.Add(note);
        }

        RgbDevices.Children.Clear();
        foreach (var key in _chips.Keys.Where(k => k != "").ToList()) _chips.Remove(key);
        foreach (var d in s.Devices)
        {
            var parts = new StackPanel { Margin = new(12, 6, 0, 0), Spacing = 6 };
            foreach (var p in d.Parts ?? [])
            {
                parts.Children.Add(RgbRow(p.Key, p.Name, $"{p.Leds} lys", d.Key, p.Leds > 0));
                if (p.MaxLeds > 0) parts.Children.Add(RgbLedCount(d, p));
            }
            RgbDevices.Children.Add(new StackPanel
            {
                Children = { RgbRow(d.Key, d.Name, d.Note == "" ? $"via {d.Via}" : $"via {d.Via}, {d.Note}", null, d.Ok), parts },
            });
        }
        ApplyRgb();
        RgbHardware.Text = s.Hardware.Count == 0 ? "Fant ingen kjente merker" : string.Join("\n", s.Hardware);
    }

    const string Detecting = "OpenRGB starter og leter etter utstyr. Det kan ta et halvt minutt.";
    bool _showingAutostart, _settingUp;
    DateTime _keepText; // svaret på et trykk skal rekke å bli lest før neste sjekk fjerner det

    void ShowAutostart(bool? on)
    {
        _showingAutostart = true;
        RgbAutostart.IsVisible = on is not null;
        RgbAutostart.IsChecked = on == true;
        _showingAutostart = false;
    }

    /// <summary>Installerer også OpenRGB hvis det mangler.</summary>
    async Task SetAutostart(bool on)
    {
        if (Program.Demo || _settingUp) return;
        _settingUp = true;
        RgbAutostart.IsEnabled = false;
        try
        {
            RgbWorking.Text = on ? "Setter opp OpenRGB. Svar ja når Windows spør, og vent litt …" : "Slår av …";
            var result = on ? await RgbSetup.Install(_stop.Token) : await RgbSetup.RemoveAutostart(_stop.Token);
            RgbWorking.Text = result switch
            {
                RgbSetup.Result.Ok => on ? Detecting : "OpenRGB starter ikke lenger sammen med Windows.",
                RgbSetup.Result.Cancelled => "Avbrutt. Ingenting er endret.",
                RgbSetup.Result.Download => "Nedlastingen virket ikke. Prøv igjen senere.",
                RgbSetup.Result.OtherInstall => "OpenRGB er installert et annet sted fra før, så Sysblikk rører det ikke. Åpne det selv.",
                RgbSetup.Result.Autostart => "Fikk ikke endret oppstarten i Windows.",
                RgbSetup.Result.NoDriver => "OpenRGB er klart, men driveren PawnIO ble ikke installert. Minne og noen hovedkort blir ikke funnet uten den.",
                _ => "OpenRGB ble ikke installert. Prøv igjen, eller hent det fra openrgb.org.",
            };
        }
        catch (OperationCanceledException) { }
        finally
        {
            _settingUp = false;
            _keepText = DateTime.UtcNow.AddSeconds(20);
            RgbAutostart.IsEnabled = true;
            ShowAutostart(_rgbState?.Autostart is null ? null : RgbSetup.Autostart);
        }
    }

    async Task CleanUp(bool undo)
    {
        if (Program.Demo || _settingUp) return;
        _settingUp = true;
        try
        {
            RgbWorking.Text = "Rydder. Svar ja når Windows spør …";
            var pc = await Task.Run(RgbScan.Read);
            bool open = await Task.Run(() => undo ? !RgbOpenSettings.CorsairIsOff || RgbOpenSettings.CorsairOnAgain() : !pc.IcueRunning || !pc.OpenRgbRunning || RgbOpenSettings.CorsairOff());
            bool admin = undo ? pc.Cleanup.CanUndo
                : pc.SignalRgbRunning || pc.Cleanup is { AuraService: true } or { SignalService: true } or { SignalStartup: true }
                  || (pc.OpenRgbExe is not null && (!pc.HasDriver || pc.OpenRgbElevated == false || (pc.OpenRgbRunning && RgbOpenSettings.Read() is { HasMemoryBus: false })));
            var result = admin ? await RgbCleanup.Run(undo, _stop.Token) : RgbSetup.Result.Ok;
            if (!undo && result != RgbSetup.Result.Cancelled) RgbControl.RestartTried = true;
            RgbWorking.Text = result switch
            {
                RgbSetup.Result.Ok when !open => "OpenRGB svarte ikke, så letingen etter Corsair der er ikke endret. Resten er ordnet.",
                RgbSetup.Result.Ok => undo ? "Det er slått på igjen." : "Ferdig. Sysblikk leter etter lysene på nytt, og det kan ta et halvt minutt.",
                RgbSetup.Result.Cancelled => "Avbrutt. Andre programmer er ikke endret.",
                RgbSetup.Result.NoDriver or RgbSetup.Result.Download => "Resten er ordnet, men driveren PawnIO ble ikke installert. Lys på minnet blir ikke funnet uten den.",
                _ => "Fikk ikke ryddet alt. Prøv igjen.",
            };
        }
        catch (OperationCanceledException) { }
        finally
        {
            _settingUp = false;
            _keepText = DateTime.UtcNow.AddSeconds(20);
        }
    }

    async Task RunRgb(RgbAction action, Button b)
    {
        b.IsEnabled = false;
        try
        {
            switch (action)
            {
                case RgbAction.GetIcueFile:
                    RgbWorking.Text = "Henter …";
                    await RgbIcue.Download(_stop.Token);
                    break;
                case RgbAction.StartIcue when RgbScan.Read().IcueExe is { } icue:
                    Process.Start(new ProcessStartInfo(icue) { UseShellExecute = true })?.Dispose();
                    RgbWorking.Text = "iCUE starter …";
                    break;
                case RgbAction.CleanUp or RgbAction.UndoCleanUp:
                    await CleanUp(action == RgbAction.UndoCleanUp);
                    break;
                case RgbAction.SetUp:
                    if (RgbScan.Read().IcueRunning && !RgbIcue.HasFile && !RgbScan.IsInstalled("OpenRGB"))
                    {
                        RgbWorking.Text = "Henter filen fra Corsair …";
                        await RgbIcue.Download(_stop.Token);
                    }
                    await SetAutostart(true);
                    break;
                case RgbAction.StartOpenRgb when RgbSetup.StartFromTask():
                    RgbWorking.Text = Detecting;
                    _keepText = DateTime.UtcNow.AddSeconds(20);
                    break;
                case RgbAction.StartOpenRgb when RgbScan.Read().OpenRgbExe is { } exe:
                    // Hovedkort og minne kan bare nås som administrator, så Windows spør om lov.
                    Process.Start(new ProcessStartInfo(exe, "--server --startminimized") { UseShellExecute = true, Verb = "runas" })?.Dispose();
                    RgbWorking.Text = Detecting;
                    _keepText = DateTime.UtcNow.AddSeconds(20);
                    break;
            }
            _rgb?.Rescan(detect: action is RgbAction.CleanUp or RgbAction.UndoCleanUp);
        }
        catch (Win32Exception) { } // avbrutt i Windows-dialogen
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            RgbWorking.Text = "Nedlastingen virket ikke. Prøv igjen senere.";
        }
        finally { b.IsEnabled = true; }
    }
}
