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

/// <summary>Panelet «RGB-lys»: én farge på alt utstyret, og en liste over hva som ble funnet på PC-en.</summary>
public partial class MainWindow
{
    static readonly (string Name, string Hex)[] RgbColors =
    [
        ("Hvit", "#ffffff"), ("Rød", "#ff0000"), ("Oransje", "#ff5000"), ("Gul", "#ffc800"), ("Grønn", "#00ff00"),
        ("Turkis", "#00ffc8"), ("Blå", "#0000ff"), ("Lilla", "#7800ff"), ("Rosa", "#ff0078"), ("Av", "#000000"),
    ];

    RgbControl? _rgb;
    RgbState? _rgbState;

    void InitRgb()
    {
        foreach (var (name, hex) in RgbColors)
        {
            var b = new Button { Classes = { "color" }, Background = new SolidColorBrush(Color.Parse(hex)) };
            ToolTip.SetTip(b, name);
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => PickRgb(Color.Parse(hex));
            RgbSwatches.Children.Add(b);
        }
        foreach (var slider in RgbSliders) slider.ColorChanged += (_, _) => FromSlider(slider.HsvColor);
        RgbBox.IsCheckedChanged += (_, _) => Change(() => _set.RgbOn = RgbBox.IsChecked == true);
        OpenRgb.Click += (_, _) => TogglePanel(RgbPanel, !RgbPanel.IsVisible);
        CloseRgb.Click += (_, _) => TogglePanel(RgbPanel, false);
        RgbRescan.Click += (_, _) => { RgbWorking.Text = "Sjekker …"; _rgb?.Rescan(); };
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

    ColorSlider[] RgbSliders => [RgbHue, RgbSaturation, RgbBrightness];

    void FromSlider(HsvColor hsv)
    {
        if (_loading) return;
        Change(() => { _set.RgbColor = Hex(hsv.ToRgb()); _set.RgbOn = true; });
        ShowRgbColor(hsv);
    }

    /// <summary>Tar HSV, ikke RGB: ellers mister glideren for farge plassen sin når lysene er hvite eller av.</summary>
    void ShowRgbColor(HsvColor hsv)
    {
        bool before = _loading;
        _loading = true;
        RgbBox.IsChecked = _set.RgbOn;
        foreach (var slider in RgbSliders) slider.HsvColor = hsv;
        _loading = before;
    }

    void PickRgb(Color c)
    {
        Change(() => { _set.RgbColor = Hex(c); _set.RgbOn = true; });
        FillRgb();
    }

    static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    void FillRgb() => ShowRgbColor(Color.Parse(_set.RgbColor).ToHsv());

    void ApplyRgb()
    {
        var c = Color.Parse(_set.RgbColor);
        RgbPreview.Background = new SolidColorBrush(c);
        _rgb?.Set(_set.RgbOn, c.R, c.G, c.B, RgbPanel.IsVisible);
    }

    void ShowRgb(RgbState s)
    {
        // Listen bygges bare på nytt når noe er endret, så den ikke hopper mens man leser.
        RgbWorking.Text = "";
        if (_rgbState is { } old && RgbControl.Report(old) == RgbControl.Report(s)) return;
        _rgbState = s;
        int ok = s.Devices.Count(d => d.Ok);
        RgbCount.Text = s.Devices.Count == 0 ? "Fant ingen lys å styre ennå" : ok == 1 ? "1 enhet kan styres" : $"{ok} enheter kan styres";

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
        foreach (var d in s.Devices)
            RgbDevices.Children.Add(new StackPanel
            {
                Opacity = d.Ok ? 1 : 0.7,
                Children =
                {
                    new TextBlock { Text = d.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Classes = { "sub" }, Text = d.Note == "" ? $"via {d.Via}" : $"via {d.Via}, {d.Note}", TextWrapping = TextWrapping.Wrap },
                },
            });
        RgbHardware.Text = s.Hardware.Count == 0 ? "Fant ingen kjente merker" : string.Join("\n", s.Hardware);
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
                case RgbAction.StartOpenRgb when RgbScan.Read().OpenRgbExe is { } exe:
                    // Hovedkort og minne kan bare nås som administrator, så Windows spør om lov.
                    Process.Start(new ProcessStartInfo(exe, "--server --startminimized") { UseShellExecute = true, Verb = "runas" })?.Dispose();
                    RgbWorking.Text = "OpenRGB starter og leter etter utstyr. Det kan ta et halvt minutt.";
                    break;
                case RgbAction.GetOpenRgb:
                    Process.Start(new ProcessStartInfo("https://openrgb.org/releases.html") { UseShellExecute = true })?.Dispose();
                    break;
            }
            _rgb?.Rescan();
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
