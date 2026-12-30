using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
namespace Puls;

/// <summary>
/// Stopper lysstyringen i andre programmer, slik at bare Sysblikk setter farger. Skjer bare når brukeren trykker på knappen, og kan angres.
/// Bare tjenestene i listen under røres. Ingenting avinstalleres, og viftestyring er egne tjenester som får være i fred.
/// </summary>
public static partial class RgbCleanup
{
    public const string Argument = "--rgb-rydd";

    // Aura startes av Armoury Crate også når oppstarten er manuell, så den må slås helt av. SignalRGB skal virke når brukeren åpner det selv.
    static readonly (string Service, string Start)[] Services = [("LightingService", "disabled"), ("SignalRgbService", "demand")];

    /// <summary>Det som var før, ligger her. Bare en administrator kan endre det.</summary>
    const string Saved = @"SOFTWARE\Sysblikk\Lys";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public record Found(bool AuraService, bool SignalService, bool SignalStartup, bool CanUndo);

    public static Found Look()
    {
        if (!OperatingSystem.IsWindows()) return new(false, false, false, false);
        try
        {
            using var saved = Registry.LocalMachine.OpenSubKey(Saved);
            return new(IsActive("LightingService"), IsActive("SignalRgbService"), Startup(Registry.CurrentUser).Count > 0, saved?.ValueCount > 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return new(false, false, false, false); }
    }

    public static Task<RgbSetup.Result> Run(bool undo, CancellationToken stop) => RgbSetup.Elevate(Argument, undo ? "angre" : "på", stop);

    /// <summary>Det som kjøres som administrator.</summary>
    public static int RunElevated(string what, string user)
    {
        if (!OperatingSystem.IsWindows()) return (int)RgbSetup.Result.Install;
        try
        {
            using var hive = Registry.Users.OpenSubKey(new SecurityIdentifier(user).Value, true);
            if (hive is null) return (int)RgbSetup.Result.Cleanup;
            if (what == "angre") { Undo(hive); return 0; }
            Clean(hive);
            return (int)RgbSetup.RestartForMemory();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException) { return (int)RgbSetup.Result.Download; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (int)RgbSetup.Result.Cleanup;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void Clean(RegistryKey hive)
    {
        using var saved = Registry.LocalMachine.CreateSubKey(Saved);
        void Remember(string name, object value, RegistryValueKind kind) { if (saved.GetValue(name) is null) saved.SetValue(name, value, kind); }

        foreach (var name in Startup(hive))
        {
            using var approved = hive.CreateSubKey(ApprovedKey);
            Remember("Oppstart:" + name, approved.GetValue(name) as byte[] ?? [], RegistryValueKind.Binary);
            approved.SetValue(name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary); // det samme som Oppgavebehandling gjør
        }
        foreach (var name in new[] { "SignalRgbLauncher", "SignalRgb" }) RgbSetup.Close(name);
        foreach (var (service, start) in Services)
        {
            if (!IsActive(service)) continue;
            Remember("Tjeneste:" + service, StartOf(service)!, RegistryValueKind.String);
            RgbSetup.Tool("sc.exe", "config", service, "start=", start);
            RgbSetup.Tool("sc.exe", "stop", service);
            for (int i = 0; i < 50 && IsRunning(service); i++) Thread.Sleep(200);
            if (IsRunning(service)) RgbSetup.Close(service);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void Undo(RegistryKey hive)
    {
        using (var saved = Registry.LocalMachine.OpenSubKey(Saved))
            foreach (var name in saved?.GetValueNames() ?? [])
            {
                if (name.StartsWith("Oppstart:") && saved!.GetValue(name) is byte[] before)
                {
                    using var approved = hive.CreateSubKey(ApprovedKey);
                    if (before.Length == 0) approved.DeleteValue(name[9..], false); else approved.SetValue(name[9..], before, RegistryValueKind.Binary);
                }
                else if (Services.FirstOrDefault(s => name == "Tjeneste:" + s.Service).Service is { } service && saved!.GetValue(name) is "auto" or "delayed-auto" or "demand" or "disabled")
                {
                    string start = (string)saved!.GetValue(name)!, id = name[9..];
                    RgbSetup.Tool("sc.exe", "config", id, "start=", start);
                    if (start.EndsWith("auto")) RgbSetup.Tool("sc.exe", "start", id);
                }
            }
        Registry.LocalMachine.DeleteSubKeyTree(Saved, false);
    }

    /// <summary>Navnene under «Run» som starter SignalRGB ved pålogging, og som ikke er slått av.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static List<string> Startup(RegistryKey hive)
    {
        using var run = hive.OpenSubKey(RunKey);
        using var approved = hive.OpenSubKey(ApprovedKey);
        return (run?.GetValueNames() ?? []).Where(n => $"{run!.GetValue(n)}".Contains("SignalRgb", StringComparison.OrdinalIgnoreCase)
            && !(approved?.GetValue(n) is byte[] { Length: > 0 } b && b[0] % 2 == 1)).ToList();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static string? StartOf(string service)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
        return key?.GetValue("Start") switch { 2 => key.GetValue("DelayedAutostart") is 1 ? "delayed-auto" : "auto", 3 => "demand", 4 => "disabled", _ => null };
    }

    /// <summary>Tjenesten finnes, og kjører nå eller starter av seg selv.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static bool IsActive(string service) => StartOf(service) is { } start && (start.EndsWith("auto") || IsRunning(service));

    static bool IsRunning(string process)
    {
        var all = Process.GetProcessesByName(process);
        foreach (var p in all) p.Dispose();
        return all.Length > 0;
    }

    /// <summary>Kjører programmet som administrator? null når det ikke kjører eller ikke kan leses.</summary>
    public static bool? IsElevated(string process)
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var p in Process.GetProcessesByName(process))
            using (p)
            {
                var handle = OpenProcess(0x1000, false, p.Id); // PROCESS_QUERY_LIMITED_INFORMATION
                if (handle == 0) continue;
                try
                {
                    // Uten administrator får vi ikke lese den som har det. Det er også et svar.
                    if (!OpenProcessToken(handle, 8, out var token)) return Marshal.GetLastPInvokeError() == 5 ? true : null;
                    try
                    {
                        // TokenIntegrityLevel: peker til en SID, der det siste tallet er nivået. Administrator er høyt (0x3000) eller mer.
                        var data = new byte[128];
                        if (!GetTokenInformation(token, 25, data, data.Length, out int size)) return null;
                        return BitConverter.ToInt32(data, size - 4) >= 0x3000;
                    }
                    finally { CloseHandle(token); }
                }
                finally { CloseHandle(handle); }
            }
        return null;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(IntPtr token, int kind, [Out] byte[] value, int size, out int needed);
}
