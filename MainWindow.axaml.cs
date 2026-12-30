using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;
namespace Puls;

public partial class MainWindow : Window
{
    readonly CancellationTokenSource _stop = new();

    Settings _set = Settings.Load();
    volatile bool _wantApps;
    Snapshot? _last;

    public MainWindow()
    {
        InitializeComponent();
        (Width, Height) = (_set.Width, _set.Height);
        InitPlacement();
        TempHelp.Click += (_, _) => FixCpuTemp();
        InitBar();
        InitSettings();
        InitUpdate();
        Apply();
        Opened += (_, _) => _ = Task.Run(Loop);
        Closing += (_, _) => SavePlacement();
        Closed += (_, _) => _stop.Cancel();
        if (Program.Demo) Title = $"{App.DisplayName} (demo med oppdiktede tall)";
    }

    async Task Loop()
    {
        ISensors? sensors = null;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                try
                {
                    sensors ??= Program.Demo ? new DemoSensors() : new WindowsSensors();
                    var s = sensors.Read(_wantApps);
                    Dispatcher.UIThread.Post(() => Show(s));
                }
                catch (Exception e)
                {
                    Dispatcher.UIThread.Post(() => Status.Text = "Kunne ikke lese sensorene: " + e.Message);
                }
            } while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) { }
        finally { sensors?.Dispose(); }
    }

    void Show(Snapshot s)
    {
        _last = s;
        string up = s.Uptime.TotalDays >= 1 ? $"{(int)s.Uptime.TotalDays} d {s.Uptime.Hours} t" : $"{s.Uptime.Hours} t {s.Uptime.Minutes} min";
        Status.Text = (Program.Demo ? "Demo: tallene er oppdiktet. " : "") + (_set.Uptime ? $"Oppetid {up}" : "");
        ShowDetails(CpuDetails, s.Cpu);
        ShowDetails(GpuDetails, s.Gpu);
        ShowApps(s.Apps);
        ShowChip(s.Cpu, "Fant ingen prosessor", CpuName, CpuLoad, CpuLine, CpuTemp, CpuDot, CpuTempNote);
        ShowChip(s.Gpu, "Fant ikke noe støttet skjermkort", GpuName, GpuLoad, GpuLine, GpuTemp, GpuDot, GpuTempNote);
        bool cpuTemp = s.Cpu?.Temp is not null;
        // Hjelp bare når den kan hjelpe: med driver og administrator er det ikke mer å gjøre.
        bool canFix = !Program.Demo && !cpuTemp && s.Cpu is not null && !(WindowsSensors.IsAdmin && WindowsSensors.HasDriver);
        TempHelp.IsVisible = canFix;
        CpuTempRow.IsVisible = CpuTempNote.IsVisible = cpuTemp;
        GpuTempBox.IsVisible = s.Gpu?.Temp is not null;
        if (canFix) ToolTip.SetTip(TempHelp, WindowsSensors.HasDriver
            ? $"Starter {App.DisplayName} på nytt som administrator"
            : "Krever den gratis driveren PawnIO. Åpner nedlastingssiden pawnio.eu");

        Bar(Ram, RamBar, RamSub, s.RamUsed, s.RamTotal, $"{Gb(s.RamUsed)} av {Gb(s.RamTotal)} GB i bruk");
        DiskLabel.Text = "Disk " + s.Drive;
        Bar(Disk, DiskBar, DiskSub, s.DiskUsed, s.DiskTotal, $"{Gb(s.DiskTotal - s.DiskUsed)} GB ledig");
        Down.Text = Rate(s.Down);
        Up.Text = Rate(s.Up);
    }

    void ShowChip(Chip? c, string missing, TextBlock name, TextBlock load, Sparkline line, TextBlock temp, Ellipse dot, TextBlock note)
    {
        name.Text = c?.Name ?? missing;
        load.Text = c?.Load is { } l ? $"{l:0} %" : "–";
        line.Push(c?.Load);
        temp.Text = c?.Temp is { } t ? $"{t:0} °C" : "–";
        dot.IsVisible = c?.Temp >= 80;
        dot.Fill = Brush(c?.Temp >= 90 ? "Critical" : "Warn");
        note.Text = c?.Temp >= 90 ? "svært varm" : c?.Temp >= 80 ? "varm" : "temperatur";
    }

    void ShowDetails(TextBlock t, Chip? c)
    {
        var parts = new List<string>();
        if (c?.ClockMhz is { } mhz) parts.Add($"{mhz / 1000:0.0} GHz");
        if (c?.Watt is { } w) parts.Add($"{w:0} W");
        if (c?.VramUsedMb is { } v) parts.Add(c.VramTotalMb is { } vt ? $"{v / 1024:0.0} av {vt / 1024:0} GB videominne" : $"{v / 1024:0.0} GB videominne");
        if (c?.FanRpm is { } rpm) parts.Add($"vifte {rpm:0} o/min");
        t.Text = string.Join("  ·  ", parts);
        t.IsVisible = _set.Details && parts.Count > 0;
    }

    void ShowApps(IReadOnlyList<RunningApp>? apps)
    {
        if (apps is null) return;
        AppsGrid.Children.Clear();
        for (int i = 0; i < apps.Count; i++)
        {
            var name = new TextBlock { Text = apps[i].Name, Classes = { "sub" } };
            var cpu = new TextBlock { Text = $"{apps[i].Cpu:0} %", FontSize = 13, FontWeight = FontWeight.SemiBold, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            ToolTip.SetTip(name, $"{apps[i].Name}: {Gb(apps[i].Ram)} GB minne");
            Grid.SetRow(name, i); Grid.SetRow(cpu, i); Grid.SetColumn(cpu, 1);
            AppsGrid.Children.Add(name); AppsGrid.Children.Add(cpu);
        }
    }

    static IBrush? Brush(string key) =>
        Avalonia.Application.Current!.TryGetResource(key, null, out var b) ? b as IBrush : null;

    static void Bar(TextBlock value, Meter bar, TextBlock sub, double used, double total, string text)
    {
        double pct = total > 0 ? used / total * 100 : 0;
        value.Text = total > 0 ? $"{pct:0} %" : "–";
        bar.Value = pct;
        sub.Text = total > 0 ? text : "Ikke tilgjengelig";
    }

    static string Gb(double bytes) => (bytes / (1L << 30)) is var g && g >= 100 ? $"{g:0}" : $"{g:0.0}";

    static string Rate(double? b) => b switch
    {
        null => "–",
        >= 1e6 => $"{b / 1e6:0.0} MB/s",
        _ => $"{b / 1e3:0} kB/s",
    };

    void FixCpuTemp()
    {
        try
        {
            if (!WindowsSensors.HasDriver) { Process.Start(new ProcessStartInfo("https://pawnio.eu") { UseShellExecute = true }); return; }
            SavePlacement(); // den nye prosessen leser innstillingene før denne er lukket
            if (!Program.Elevate()) return;
            Updater.SkipOnExit = true; // den nye prosessen bruker exe-filen
            Close();
        }
        catch (System.ComponentModel.Win32Exception) { } // avbrutt i Windows-dialogen
    }
}
