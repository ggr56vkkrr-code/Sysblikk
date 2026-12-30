using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Puls;

/// <summary>
/// Leser og endrer innstillingene i OpenRGB mens det kjører. OpenRGB.NET mangler dette, som kom med OpenRGB 1.0 (protokoll 6).
/// Brukes til å la iCUE være alene om Corsair-utstyret, og til å se om OpenRGB når minnet.
/// </summary>
public static class RgbOpenSettings
{
    const uint AskVersion = 40, SetFlags = 52, ServerFlags = 53, DetectionComplete = 103, GetBuses = 120, Rescan = 140, GetSettings = 250, ModifySettings = 252, SaveSettings = 254;

    /// <summary>Buses er kontaktene OpenRGB har til minne og hovedkort (SMBus). Corsair er letingen etter Corsair-utstyr som er på.</summary>
    public record Info(IReadOnlyList<string> Buses, IReadOnlyList<string> Corsair)
    {
        /// <summary>OpenRGB burde nådd minnet, men gjør det ikke. Svarer driveren at PC-en ikke støttes, hjelper det ikke å prøve igjen.</summary>
        public bool MemoryFailed { get; init; }
    }

    // Det vi har slått av, så det kan slås på igjen.
    static readonly string OffFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Puls", "openrgb-corsair-av.json");

    public static bool CorsairIsOff => File.Exists(OffFile);

    /// <summary>null når OpenRGB ikke svarer eller er for gammelt.</summary>
    public static Info? Read() => Use(s =>
    {
        var buses = Buses(s);
        return new Info(buses, Corsair(s))
        {
            MemoryFailed = !buses.Any(b => b.Contains("PawnIO")) && Log().Count(l => l.Contains("(unsupported)")) < 4, // Intel, AMD to ganger og Nuvoton
        };
    });

    /// <summary>
    /// Ber OpenRGB lete etter utstyr på nytt, og venter til det er ferdig. OpenRGB tåler ikke at det spørres igjen mens det leter:
    /// da får det alt dobbelt. Derfor må den som kaller vente på svaret, og ikke spørre rett etter at OpenRGB er startet.
    /// </summary>
    public static bool Detect() => Use(s =>
    {
        Send(s, Rescan, []);
        s.ReadTimeout = 90_000;
        Receive(s, DetectionComplete, 100_000);
        return true;
    });

    /// <summary>Det OpenRGB selv skriver om kontakten med minne og hovedkort ved siste leting. Til rapporten.</summary>
    public static List<string> Log()
    {
        try
        {
            var file = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenRGB", "logs"))
                .GetFiles("OpenRGB_*.log").OrderByDescending(f => f.Name).FirstOrDefault();
            if (file is null) return [];
            using var r = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var found = new List<string>();
            int searches = 0;
            while (r.ReadLine() is { } line)
            {
                if (line.Contains("Start device detection")) { searches++; found.Clear(); }
                else if (line.Contains("<p>")) continue; // en melding til brukeren, ikke hva som skjedde
                else if (line.Contains("PawnIO") || line.Contains("SMBus") || line.Contains("DRAM") && line.Contains("Registering") || line.Contains("rescan events"))
                    found.Add(line[(line.LastIndexOf(']') + 1)..].Trim());
            }
            return [$"Har lett {searches} ganger siden start", .. found.Take(25)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static bool CorsairOff() => Use(s =>
    {
        var on = Corsair(s);
        if (on.Count == 0) return true;
        // Skrives først, så det alltid kan angres.
        var before = OffList();
        Directory.CreateDirectory(Path.GetDirectoryName(OffFile)!);
        File.WriteAllText(OffFile, JsonSerializer.Serialize(before.Union(on)));
        Change(s, on, false);
        return Corsair(s).Count == 0;
    });

    public static bool CorsairOnAgain() => Use(s =>
    {
        Change(s, OffList(), true);
        File.Delete(OffFile);
        return true;
    });

    static List<string> OffList()
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(OffFile)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    static void Change(Stream s, IEnumerable<string> detectors, bool on)
    {
        var list = new JsonObject(detectors.Select(d => KeyValuePair.Create(d, (JsonNode?)JsonValue.Create(on))));
        Send(s, ModifySettings, Text(new JsonObject { ["Detectors"] = new JsonObject { ["detectors"] = list } }.ToJsonString()));
        Send(s, SaveSettings, []);
    }

    static List<string> Corsair(Stream s)
    {
        Send(s, GetSettings, Text("Detectors"));
        var all = JsonNode.Parse(Encoding.UTF8.GetString(Receive(s, GetSettings)).TrimEnd('\0'))?["detectors"] as JsonObject;
        return all?.Where(d => d.Key.Contains("Corsair", StringComparison.OrdinalIgnoreCase) && d.Value?.GetValueKind() == JsonValueKind.True).Select(d => d.Key).ToList() ?? [];
    }

    static List<string> Buses(Stream s)
    {
        Send(s, GetBuses, []);
        var data = Receive(s, GetBuses);
        // Størrelse (4), antall (2), så for hver: navn[512] og seks heltall
        const int size = 536;
        return Enumerable.Range(0, BitConverter.ToUInt16(data, 4)).Select(i => Encoding.UTF8.GetString(data, 6 + i * size, 512).Split('\0')[0]).ToList();
    }

    static T? Use<T>(Func<Stream, T> use)
    {
        try
        {
            using var tcp = new TcpClient { ReceiveTimeout = 3000, SendTimeout = 3000 };
            if (!tcp.ConnectAsync(IPAddress.Loopback, 6742).Wait(1000)) return default;
            var s = tcp.GetStream();
            Send(s, AskVersion, BitConverter.GetBytes(6));
            if (BitConverter.ToUInt32(Receive(s, AskVersion)) < 6) return default;
            // Be om å regnes som en del av OpenRGB på denne PC-en. Andre får ikke endre innstillinger.
            Send(s, SetFlags, BitConverter.GetBytes(1u << 16));
            if ((BitConverter.ToUInt32(Receive(s, ServerFlags)) & (1u << 16)) == 0) return default;
            return use(s);
        }
        catch (Exception e) when (e is SocketException or IOException or AggregateException or JsonException or UnauthorizedAccessException or ArgumentException) { return default; }
    }

    static byte[] Text(string s) => [.. Encoding.UTF8.GetBytes(s), 0];

    static void Send(Stream s, uint packet, byte[] data) =>
        s.Write([.. "ORGB"u8, 0, 0, 0, 0, .. BitConverter.GetBytes(packet), .. BitConverter.GetBytes(data.Length), .. data]);

    /// <summary>OpenRGB sender også kvitteringer og nyheter. De hoppes over.</summary>
    static byte[] Receive(Stream s, uint packet, int skip = 200)
    {
        var head = new byte[16];
        for (int i = 0; i < skip; i++)
        {
            s.ReadExactly(head);
            int size = BitConverter.ToInt32(head, 12);
            if (!head.AsSpan(0, 4).SequenceEqual("ORGB"u8) || size is < 0 or > 50_000_000) break;
            var data = new byte[size];
            s.ReadExactly(data);
            if (BitConverter.ToUInt32(head, 8) == packet) return data;
        }
        throw new IOException("Uventet svar fra OpenRGB");
    }
}
