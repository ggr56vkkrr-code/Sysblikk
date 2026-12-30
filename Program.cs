using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
namespace Puls;

static class Program
{
    /// <summary>--demo viser oppdiktede tall, kun for å se på utseendet.</summary>
    public static bool Demo;

    [STAThread]
    public static void Main(string[] args)
    {
        Demo = args.Contains("--demo");
        // --rgb-rapport <fil> skriver hva som finnes av RGB-utstyr. Med --hent-icue hentes filen fra Corsair først.
        if (Array.IndexOf(args, "--rgb-rapport") is >= 0 and var i && i + 1 < args.Length)
        {
            RgbControl.WriteReport(args[i + 1], args.Contains("--hent-icue"));
            return;
        }
        if (Array.IndexOf(args, RgbSetup.Argument) is >= 0 and var j && j + 2 < args.Length)
        {
            Environment.ExitCode = RgbSetup.RunElevated(args[j + 1], args[j + 2]);
            return;
        }
        if (Array.IndexOf(args, RgbCleanup.Argument) is >= 0 and var k && k + 1 < args.Length)
        {
            // Avinstalleren kaller uten bruker. Da må vi spørre Windows om lov først.
            Environment.ExitCode = k + 2 < args.Length ? RgbCleanup.RunElevated(args[k + 1], args[k + 2])
                : (int)RgbCleanup.Run(args[k + 1] == "angre", default).GetAwaiter().GetResult();
            return;
        }
        if (!Demo && Settings.Load().AutoUpdate && Updater.InstallPending()) return;
        // --no-elevate settes på den nye prosessen, slik at den aldri kan starte seg selv om igjen i ring.
        if (OperatingSystem.IsWindows() && !Demo && !args.Contains(NoElevate)
            && Settings.Load().AutoAdmin && NeedsAdmin() && Elevate()) return;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Updater.InstallOnExit(MainWindow.RestartAfterUpdate);
    }

    const string NoElevate = "--no-elevate";

    [MethodImpl(MethodImplOptions.NoInlining)] // sensorbiblioteket finnes bare på Windows
    static bool NeedsAdmin()
    {
        try { return !WindowsSensors.IsAdmin && WindowsSensors.HasDriver; }
        catch (Exception) { return false; }
    }

    /// <summary>Starter programmet på nytt som administrator. false hvis brukeren svarte nei i Windows-dialogen.</summary>
    public static bool Elevate()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, NoElevate) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception) { return false; }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
