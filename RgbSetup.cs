using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
namespace Puls;

/// <summary>
/// Installerer OpenRGB og det det trenger, og lar det starte sammen med Windows. Skjer bare når brukeren har trykket på knappen.
/// Sysblikk starter seg selv som administrator med --openrgb-oppsett, så Windows spør én gang for alt.
/// Alt hentes uendret fra dem som lager det, og kontrolleres mot kontrollsummen. Det som finnes fra før, røres ikke.
/// </summary>
public static class RgbSetup
{
    public enum Result { Ok, Cancelled, Download, Install, OtherInstall, Autostart, NoDriver, Cleanup }

    public const string Argument = "--openrgb-oppsett";
    const string TaskName = "Sysblikk OpenRGB"; // står også i installer/installer.nsi

    record Package(string Url, string Sha, string Extension);

    // Ny versjon: bytt adresse og kontrollsum. Begge står i manifestene til winget (microsoft/winget-pkgs).
    static readonly Package
        OpenRgb = new("https://github.com/CalcProgrammer1/OpenRGB/releases/download/release_1.1/OpenRGB_1.1_Windows_64_8e16de2.msi",
            "a4ce48a5e1532750ad4f5248424d42f7f2c710775cee88db070ccdb63c549caa", ".msi"),
        PawnIo = new("https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe",
            "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032", ".exe"),
        VisualC = new("https://download.visualstudio.microsoft.com/download/pr/6f02464a-5e9b-486d-a506-c99a17db9a83/8995548DFFFCDE7C49987029C764355612BA6850EE09A7B6F0FDDC85BDC5C280/VC_redist.x64.exe",
            "8995548dfffcde7c49987029c764355612ba6850ee09a7b6f0fddc85bdc5c280", ".exe");

    public static string OpenRgbExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenRGB", "OpenRGB.exe");

    static bool? _autostart;

    /// <summary>Oppgaven ligger i Oppgaveplanlegging i Windows. Svaret huskes til vi selv endrer den, for å slippe å spørre i ett sett.</summary>
    public static bool Autostart => _autostart ??= Tool("schtasks.exe", "/Query", "/TN", TaskName) == 0;

    /// <summary>OpenRGB har sitt eget valg for å starte sammen med Windows. Da legger vi ikke til enda en.</summary>
    public static bool OwnAutostart =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "OpenRGB.lnk"));

    /// <summary>Installerer det som mangler, slår på oppstart og starter OpenRGB.</summary>
    public static Task<Result> Install(CancellationToken stop) => Elevate(Argument, "på", stop);

    /// <summary>Oppgaven kan slettes av brukeren den gjelder for. Går ikke det, spør Windows om lov.</summary>
    public static async Task<Result> RemoveAutostart(CancellationToken stop)
    {
        await Task.Run(() => Tool("schtasks.exe", "/Delete", "/TN", TaskName, "/F"), stop);
        _autostart = null;
        return Autostart ? await Elevate(Argument, "av", stop) : Result.Ok;
    }

    /// <summary>Starter OpenRGB gjennom oppgaven, og da spør ikke Windows om lov.</summary>
    public static bool StartFromTask() => Autostart && Tool("schtasks.exe", "/Run", "/TN", TaskName) == 0;

    /// <summary>Når oppgaven sist kjørte, og hva den svarte. Til rapporten når OpenRGB ikke er der. Rekkefølgen i listen er lik på alle språk.</summary>
    public static string LastStart()
    {
        if (!OperatingSystem.IsWindows()) return "";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), ["/Query", "/TN", TaskName, "/FO", "CSV", "/V", "/NH"])
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            var parts = p.StandardOutput.ReadToEnd().Split("\",\"");
            return parts.Length > 6 ? $"{parts[5]}, svar {parts[6]}" : "";
        }
        catch (Win32Exception) { return ""; }
    }

    public static async Task<Result> Elevate(string argument, string what, CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows()) return Result.Install;
        try
        {
            // Svarer noen andre på spørsmålet med sin konto, skal oppgaven likevel gjelde for den som er logget på.
            using var me = WindowsIdentity.GetCurrent();
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{argument} {what} {me.User}") { UseShellExecute = true, Verb = "runas" });
            if (p is null) return Result.Install;
            await p.WaitForExitAsync(stop);
            return Enum.IsDefined((Result)p.ExitCode) ? (Result)p.ExitCode : Result.Install;
        }
        catch (Win32Exception) { return Result.Cancelled; }
        finally { _autostart = null; }
    }

    /// <summary>Det som kjøres som administrator. Svaret er avslutningskoden.</summary>
    public static int RunElevated(string what, string user)
    {
        if (!OperatingSystem.IsWindows()) return (int)Result.Install;
        try
        {
            if (what == "av") return (int)(Tool("schtasks.exe", "/Delete", "/TN", TaskName, "/F") == 0 ? Result.Ok : Result.Autostart);
            var sid = new SecurityIdentifier(user);
            bool driver = true;
            if (!File.Exists(OpenRgbExe))
            {
                if (RgbScan.IsInstalled("OpenRGB")) return (int)Result.OtherInstall;
                if (!HasVisualC() && Setup(VisualC, "/install", "/quiet", "/norestart") is not (0 or 3010 or 1638)) return (int)Result.Install;
                // Tjenesten i OpenRGB er merket som eksperimentell, så bare selve programmet tas med.
                if (Setup(OpenRgb, "/qn", "/norestart", "ADDLOCAL=OpenRGBApplication") is not (0 or 3010) || !File.Exists(OpenRgbExe)) return (int)Result.Install;
                // Uten driveren finner ikke OpenRGB minne og noen hovedkort. Resten virker likevel.
                if (!HasDriver()) { try { Setup(PawnIo, "-install", "-silent"); } catch (Exception e) when (IsDownload(e)) { } driver = HasDriver(); }
            }
            if (!OwnAutostart && !AddTask(sid)) return (int)Result.Autostart;
            if (!IsRunning()) { _autostart = null; StartFromTask(); }
            return (int)(driver ? Result.Ok : Result.NoDriver);
        }
        catch (Exception e) when (IsDownload(e)) { return (int)Result.Download; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException) { return (int)Result.Install; }
    }

    /// <summary>Installert er ikke nok: driveren må også være startet. Å få nei når man åpner den, betyr at den kjører.</summary>
    public static bool DriverRuns()
    {
        try { File.OpenHandle(@"\\?\GLOBALROOT\Device\PawnIO").Dispose(); return true; }
        catch (UnauthorizedAccessException) { return true; }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Minne og noen hovedkort krever driveren, og at OpenRGB kjører som administrator. Kjøres som administrator.</summary>
    public static Result RestartForMemory()
    {
        if (!File.Exists(OpenRgbExe)) return Result.Ok;
        bool driver = HasDriver(), hadDriver = driver;
        if (!driver) { Setup(PawnIo, "-install", "-silent"); driver = HasDriver(); }
        if (driver && !DriverRuns()) Tool("sc.exe", "start", "PawnIO");
        if (IsRunning() && (RgbCleanup.IsElevated("OpenRGB") == false || driver != hadDriver || RgbOpenSettings.Read() is { HasMemoryBus: false }))
        {
            Close("OpenRGB");
            if (!StartFromTask()) Process.Start(new ProcessStartInfo(OpenRgbExe, "--server --startminimized") { UseShellExecute = false })?.Dispose();
        }
        return driver ? Result.Ok : Result.NoDriver;
    }

    /// <summary>Programmene legger seg ved klokka når vinduet lukkes, så de må avsluttes.</summary>
    public static void Close(string process)
    {
        foreach (var p in Process.GetProcessesByName(process))
            using (p)
                try { p.Kill(); p.WaitForExit(5000); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    static bool IsDownload(Exception e) => e is HttpRequestException or InvalidDataException or OperationCanceledException;

    /// <summary>Leses fra registeret hver gang. Sensorbiblioteket husker det første svaret, og ser ikke en driver som nettopp er installert.</summary>
    public static bool HasDriver()
    {
        if (!OperatingSystem.IsWindows()) return false;
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            if (key is not null) return true;
        }
        return false;
    }

    static bool IsRunning()
    {
        var all = Process.GetProcessesByName("OpenRGB");
        foreach (var p in all) p.Dispose();
        return all.Length > 0;
    }

    static bool HasVisualC()
    {
        string dll = Path.Combine(Environment.SystemDirectory, "msvcp140.dll");
        if (!File.Exists(dll)) return false;
        var v = FileVersionInfo.GetVersionInfo(dll);
        return v.FileMajorPart > 14 || (v.FileMajorPart == 14 && v.FileMinorPart >= 40);
    }

    /// <summary>Filen ligger i en mappe andre programmer kan skrive i. Den holdes derfor åpen fra den er kontrollert til den er kjørt.</summary>
    static int Setup(Package package, params string[] arguments)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var bytes = http.GetByteArrayAsync(package.Url).GetAwaiter().GetResult();
        return WithFile(bytes, package.Extension, file =>
        {
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (Convert.ToHexStringLower(SHA256.HashData(s)) != package.Sha) throw new InvalidDataException("Kontrollsummen stemmer ikke");
                return package.Extension == ".msi" ? Tool("msiexec.exe", ["/i", file, .. arguments]) : Run(file, arguments);
            }
        });
    }

    static int WithFile(byte[] bytes, string extension, Func<string, int> use)
    {
        var folder = Directory.CreateTempSubdirectory("sysblikk-");
        try
        {
            string file = Path.Combine(folder.FullName, "oppsett" + extension);
            File.WriteAllBytes(file, bytes);
            return use(file);
        }
        finally { try { folder.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>
    /// Hovedkort og minne kan bare nås som administrator. Oppgaven gir OpenRGB det ved pålogging uten at Windows spør hver gang.
    /// Brukeren får lese, starte og slette oppgaven, men ikke endre den.
    /// </summary>
    static bool AddTask(SecurityIdentifier user)
    {
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starter OpenRGB i bakgrunnen, så Sysblikk kan styre lysene. Kan slås av i Sysblikk.</Description>
                <SecurityDescriptor>D:(A;;FA;;;BA)(A;;FA;;;SY)(A;;FRFXSD;;;{user})</SecurityDescriptor>
              </RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(OpenRgbExe)}</Command><Arguments>--server --startminimized</Arguments></Exec></Actions>
            </Task>
            """;
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xml)).ToArray();
        return WithFile(bytes, ".xml", file =>
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var now = new byte[bytes.Length + 1];
            if (s.ReadAtLeast(now, now.Length, false) != bytes.Length || !now.AsSpan(0, bytes.Length).SequenceEqual(bytes)) return -1;
            return Tool("schtasks.exe", "/Create", "/TN", TaskName, "/XML", file, "/F");
        }) == 0;
    }

    public static int Tool(string name, params string[] arguments) =>
        OperatingSystem.IsWindows() ? Run(Path.Combine(Environment.SystemDirectory, name), arguments) : -1;

    static int Run(string file, string[] arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true });
        p!.WaitForExit();
        return p.ExitCode;
    }
}
