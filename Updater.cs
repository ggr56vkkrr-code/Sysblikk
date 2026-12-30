using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
namespace Puls;

/// <summary>
/// Henter nye versjoner fra utgivelsene på GitHub. Installeren lastes ned i bakgrunnen, kontrolleres mot
/// kontrollsummen GitHub oppgir, og kjøres stille når programmet lukkes, eller ved neste start hvis PC-en ble slått av.
/// </summary>
public static class Updater
{
    static readonly TimeSpan Interval = TimeSpan.FromHours(6), Retry = TimeSpan.FromMinutes(30);

    /// <summary>Adressen står i Puls.csproj (UpdateFeed), så testen kan bygge en utgave som spør en lokal tjener.</summary>
    static readonly string Feed = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "UpdateFeed").Value!;

    public static Version Current { get; } = ThreeParts(typeof(Updater).Assembly.GetName().Version!);

    static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Puls", "oppdatering");

    // Samme faste id som i installer/installer.nsi.
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Puls-hardwaremonitor";

    /// <summary>Page er satt når programmet ikke er installert, og brukeren må laste ned selv.</summary>
    public record Update(Version Version, string? File, string Sha256, string Page);

    static volatile Update? _ready;

    /// <summary>Settes når vinduet lukkes av en grunn der installeren ikke skal starte.</summary>
    public static bool SkipOnExit;

    /// <summary>Kjører til programmet lukkes. <paramref name="found"/> kalles når en ny versjon er klar.</summary>
    public static async Task Run(Func<bool> enabled, Action<Update> found, CancellationToken stop)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stop); // la programmet starte ferdig først
            while (true)
            {
                var wait = TimeSpan.FromMinutes(1); // avslått: se etter om brukeren slår det på
                if (enabled())
                {
                    try
                    {
                        if (await Check(stop) is { } u && u.Version != _ready?.Version) { _ready = u; found(u); }
                        wait = Interval;
                    }
                    // Uten nett, full disk, uventet svar: programmet skal virke som før, og vi prøver igjen senere.
                    catch (Exception e) when (!stop.IsCancellationRequested) { Debug.WriteLine(e); wait = Retry; }
                }
                await Task.Delay(wait, stop);
            }
        }
        catch (OperationCanceledException) { }
    }

    static async Task<Update?> Check(CancellationToken stop)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Sysblikk");
        using var json = JsonDocument.Parse(await http.GetStringAsync(Feed, stop));
        var release = json.RootElement;
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()!.TrimStart('v'), out var parsed)) return null;
        var version = ThreeParts(parsed);
        if (version <= Current) return null;

        string page = release.GetProperty("html_url").GetString()!;
        if (!IsInstalled) return new(version, null, "", page);

        var asset = release.GetProperty("assets").EnumerateArray().First(a => a.GetProperty("name").GetString()!.EndsWith("-Setup.exe"));
        string digest = asset.GetProperty("digest").GetString() ?? "";
        if (!digest.StartsWith("sha256:")) throw new InvalidDataException("Utgivelsen mangler kontrollsum");
        string sha = digest["sha256:".Length..].ToLowerInvariant();
        if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Ugyldig kontrollsum");

        string file = Path.Combine(Folder, $"{version}-{sha}.exe");
        if (OpenVerified(file, sha) is { } existing) { existing.Dispose(); return new(version, file, sha, page); }

        Directory.CreateDirectory(Folder);
        foreach (var old in Directory.GetFiles(Folder)) TryDelete(old);
        string tmp = file + ".tmp";
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(TimeSpan.FromMinutes(30));
            await using var from = await http.GetStreamAsync(asset.GetProperty("browser_download_url").GetString(), limit.Token);
            await using var to = File.Create(tmp);
            await from.CopyToAsync(to, limit.Token);
        }
        using (var check = OpenVerified(tmp, sha))
            if (check is null) { TryDelete(tmp); throw new InvalidDataException("Kontrollsummen stemmer ikke"); }
        File.Move(tmp, file, true);
        return new(version, file, sha, page);
    }

    /// <summary>
    /// Ved oppstart: installer en versjon som ble hentet forrige gang, men ikke installert fordi PC-en ble slått av.
    /// true betyr at installeren er i gang og starter programmet igjen. Hver versjon prøves bare én gang her.
    /// </summary>
    public static bool InstallPending()
    {
        try
        {
            // Som administrator stoler vi bare på en kontrollsum hentet i samme kjøring, ikke på filer i brukerens mappe.
            if (!Directory.Exists(Folder) || Environment.IsPrivilegedProcess || !IsInstalled) return false;
            foreach (var file in Directory.GetFiles(Folder, "*.exe"))
            {
                var parts = Path.GetFileNameWithoutExtension(file).Split('-');
                if (parts.Length != 2 || !Version.TryParse(parts[0], out var version) || version <= Current)
                {
                    TryDelete(file);
                    TryDelete(file + ".forsokt");
                    continue;
                }
                if (File.Exists(file + ".forsokt") || OthersRunning) continue;
                File.WriteAllText(file + ".forsokt", "");
                if (Launch(file, parts[1], restart: true)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>Når programmet er lukket. Installeren venter til exe-filen er fri.</summary>
    public static void InstallOnExit(bool restart)
    {
        if (_ready is { File: { } file } u && !SkipOnExit && !OthersRunning) Launch(file, u.Sha256, restart);
    }

    static bool Launch(string file, string sha, bool restart)
    {
        try
        {
            // Filen holdes åpen til installeren er startet, så den ikke kan byttes ut etter kontrollen.
            using var verified = OpenVerified(file, sha);
            if (verified is null) return false;
            var start = new ProcessStartInfo(file) { WorkingDirectory = Path.GetTempPath(), ArgumentList = { "/S", "/UPDATE" } };
            if (restart) start.ArgumentList.Add("/RESTART");
            using var p = Process.Start(start);
            return p is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { return false; }
    }

    static FileStream? OpenVerified(string file, string sha)
    {
        if (!File.Exists(file)) return null;
        var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexStringLower(SHA256.HashData(s)) == sha) return s;
        s.Dispose();
        return null;
    }

    /// <summary>false når exe-filen er kopiert et annet sted: da ville installeren ha oppdatert feil fil.</summary>
    static bool IsInstalled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string dir && dir != ""
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), Path.GetDirectoryName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);
        }
    }

    static bool OthersRunning
    {
        get
        {
            using var me = Process.GetCurrentProcess();
            var all = Process.GetProcessesByName(me.ProcessName);
            foreach (var p in all) p.Dispose();
            return all.Length > 1;
        }
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static Version ThreeParts(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
