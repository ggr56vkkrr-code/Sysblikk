using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
namespace Puls;

/// <summary>Det som finnes av RGB-programmer og utstyr på akkurat denne PC-en. Leser bare fra Windows, og snakker ikke med utstyret.</summary>
public record RgbPc(bool IcueRunning, bool IcueInstalled, bool OpenRgbRunning, bool OpenRgbInstalled, string? OpenRgbExe,
    bool OpenRgbAutostart, bool OpenRgbOwnAutostart, string? IcueExe, RgbCleanup.Found Cleanup, bool? OpenRgbElevated, bool HasDriver, bool SignalRgbRunning, IReadOnlyList<string> OthersRunning, IReadOnlyList<string> Hardware, bool HasCorsair);

public static partial class RgbScan
{
    /// <summary>Andre programmer som kan sette farge på det samme utstyret. Navnet er starten på navnet til prosessen.</summary>
    static readonly (string Process, string Name)[] Others =
    [
        ("Razer Synapse", "Razer Synapse"), ("RazerAppEngine", "Razer Synapse"),
        ("lghub", "Logitech G HUB"), ("MSI Center", "MSI Center"), ("MysticLight", "MSI Mystic Light"), ("RGBFusion", "Gigabyte RGB Fusion"),
        ("NZXT CAM", "NZXT CAM"), ("SteelSeriesGG", "SteelSeries GG"), ("L-Connect", "Lian Li L-Connect"),
    ];

    // Leverandørnumre for USB. At utstyret finnes betyr ikke at det har lys, så teksten sier bare «kan ha lys».
    static readonly Dictionary<string, string> UsbVendors = new()
    {
        ["1B1C"] = "Corsair", ["1532"] = "Razer", ["046D"] = "Logitech", ["1038"] = "SteelSeries", ["0B05"] = "ASUS", ["1462"] = "MSI", ["0DB0"] = "MSI",
        ["048D"] = "ITE (ofte Gigabyte-hovedkort)", ["26CE"] = "ASRock", ["1E71"] = "NZXT", ["0CF2"] = "Lian Li", ["2516"] = "Cooler Master",
        ["0951"] = "HyperX/Kingston", ["1E7D"] = "Roccat", ["264A"] = "Thermaltake", ["31E3"] = "Wooting", ["3633"] = "DeepCool",
    };

    static readonly Dictionary<string, string> CardMakers = new()
    {
        ["1043"] = "ASUS", ["1462"] = "MSI", ["1458"] = "Gigabyte", ["3842"] = "EVGA", ["19DA"] = "Zotac", ["1569"] = "Palit",
        ["10B0"] = "Gainward", ["196E"] = "PNY", ["10DE"] = "NVIDIA", ["1DA2"] = "Sapphire", ["148C"] = "PowerColor", ["1EAE"] = "XFX", ["1849"] = "ASRock",
    };

    public static RgbPc Read()
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { running.Add(p.ProcessName); } catch (InvalidOperationException) { } // avsluttet i mellomtiden

        string openRgb = RgbSetup.OpenRgbExe;
        var installed = InstalledPrograms();
        bool Has(string name) => installed.Any(i => i.Contains(name, StringComparison.OrdinalIgnoreCase));
        var usb = UsbMakers();
        return new(
            running.Contains("iCUE"), running.Contains("iCUE") || Has("iCUE"),
            running.Contains("OpenRGB"), running.Contains("OpenRGB") || File.Exists(openRgb) || Has("OpenRGB"), File.Exists(openRgb) ? openRgb : null,
            RgbSetup.Autostart, RgbSetup.OwnAutostart, IcueExe(),
            RgbCleanup.Look(), RgbCleanup.IsElevated("OpenRGB"), RgbSetup.HasDriver(),
            running.Contains("SignalRgb"),
            Others.Where(o => running.Any(r => r.StartsWith(o.Process, StringComparison.OrdinalIgnoreCase))).Select(o => o.Name).Distinct().ToList(),
            [.. Board(), .. GraphicsCard(), .. usb.Select(m => $"USB-utstyr fra {m}")], usb.Contains("Corsair"));
    }

    public static bool IsInstalled(string name) => InstalledPrograms().Any(i => i.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Mappen har versjonen i navnet, for eksempel «Corsair iCUE5 Software».</summary>
    static string? IcueExe()
    {
        var root = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Corsair"));
        try
        {
            return root.Exists ? root.GetDirectories("*iCUE*").OrderByDescending(d => d.Name)
                .SelectMany(d => new[] { "iCUE Launcher.exe", "iCUE.exe" }.Select(f => Path.Combine(d.FullName, f))).FirstOrDefault(File.Exists) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static List<string> InstalledPrograms()
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows()) return names;
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default) })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var list = root.OpenSubKey(path);
                foreach (var id in list?.GetSubKeyNames() ?? [])
                {
                    using var key = list!.OpenSubKey(id);
                    if (key?.GetValue("DisplayName") is string name) names.Add(name);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names;
    }

    static IEnumerable<string> Board()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (key?.GetValue("BaseBoardProduct") is string { Length: > 0 } product)
            yield return $"Hovedkort: {key.GetValue("BaseBoardManufacturer")} {product}";
    }

    static List<string> UsbMakers() => DeviceIds("USB")
        .Select(id => id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase) is >= 0 and var i && id.Length >= i + 8 ? id.Substring(i + 4, 4).ToUpperInvariant() : "")
        .Where(UsbVendors.ContainsKey).Select(v => UsbVendors[v]).Distinct().Order().ToList();

    /// <summary>De fire siste sifrene i SUBSYS er den som har laget selve kortet.</summary>
    static IEnumerable<string> GraphicsCard()
    {
        var ids = DeviceIds("PCI");
        // Innebygd AMD-grafikk oppgir hovedkortet som produsent, så et NVIDIA-kort går foran.
        foreach (var chip in new[] { "VEN_10DE", "VEN_1002" })
        {
            var makers = ids.Where(id => id.Contains(chip, StringComparison.OrdinalIgnoreCase))
                .Select(id => id.IndexOf("SUBSYS_", StringComparison.OrdinalIgnoreCase) is >= 0 and var i && id.Length >= i + 15 ? id.Substring(i + 11, 4).ToUpperInvariant() : "")
                .Where(CardMakers.ContainsKey).Select(m => CardMakers[m]).Distinct().ToList();
            if (makers.Count > 0) return makers.Select(m => $"Skjermkort fra {m}");
        }
        return [];
    }

    /// <summary>Bare utstyr som er koblet til nå. Windows husker også alt som har vært koblet til før.</summary>
    static string[] DeviceIds(string bus)
    {
        if (!OperatingSystem.IsWindows()) return [];
        const uint byBus = 0x1, present = 0x100;
        if (CM_Get_Device_ID_List_Size(out uint size, bus, byBus | present) != 0 || size == 0) return [];
        var buffer = new char[size];
        return CM_Get_Device_ID_List(bus, buffer, size, byBus | present) != 0 ? [] : new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Get_Device_ID_List_Size(out uint size, string filter, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Get_Device_ID_List(string filter, [Out] char[] buffer, uint size, uint flags);
}
