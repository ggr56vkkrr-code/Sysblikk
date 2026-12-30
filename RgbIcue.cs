using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
namespace Puls;

/// <summary>
/// Styrer Corsair-utstyr gjennom iCUE sin egen tilkobling for andre programmer (iCUE SDK 4). iCUE fortsetter å kjøre
/// og er den eneste som snakker med utstyret. Når vi kobler fra, viser iCUE sine egne farger igjen.
/// Lisensen lar oss ikke dele ut dll-en, så brukeren henter den fra Corsair med et trykk.
/// </summary>
public sealed class RgbIcue : IDisposable
{
    // Ny versjon: bytt adresse og begge kontrollsummene.
    const string Url = "https://github.com/CorsairOfficial/cue-sdk/releases/download/v4.0.84/iCUESDK_4.0.84.zip";
    const string ZipSha = "eb4414cf505145f3e507dc839ad587bf7ca684d64be3d9a834f416a136736d5d";
    const string DllSha = "d72fd819b91fd1d3b0c3db2ea17a47dcfe3b38e26269aa967ecfee10d2e93884";
    const string Name = "iCUESDK.x64_2019.dll";
    static readonly string Dll = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Puls", "icue", Name);

    public enum Link { MissingFile, CannotLoad, Waiting, Refused, Connected }

    /// <summary>Detail er det iCUE oppgir om kanalene, til rapporten.</summary>
    public record Device(string Name, byte[] Id, uint[] Leds, IReadOnlyList<Part> Parts, string Detail);
    /// <summary>En vifte, en lyslist eller en gruppe lys. Key er unik innenfor enheten.</summary>
    public record Part(string Key, string Name, uint[] Leds);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void StateChanged(IntPtr context, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ConnectFn(StateChanged changed, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DisconnectFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DevicesFn(ref int typeMask, int max, [Out] byte[] devices, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PositionsFn(byte[] id, int max, [Out] byte[] positions, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ColorsFn(byte[] id, int count, byte[] colors);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ReadPropertyFn(byte[] id, int property, uint index, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FreePropertyFn(IntPtr data);

    static IntPtr _lib;
    readonly StateChanged _changed; // må leve så lenge iCUE kan kalle den
    readonly ManualResetEventSlim _connected = new();
    volatile int _state;
    bool _open;

    public RgbIcue() => _changed = (_, data) =>
    {
        _state = Marshal.ReadInt32(data);
        if (_state == 6) _connected.Set(); else _connected.Reset();
    };

    static T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));

    public static bool HasFile => File.Exists(Dll);

    public Link Connect()
    {
        if (_lib == 0)
        {
            if (!HasFile) return Link.MissingFile;
            try
            {
                // Filen ligger i brukerens mappe, så den kontrolleres hver gang og holdes åpen til den er lastet.
                using var s = new FileStream(Dll, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (Sha(s) != DllSha) return Link.MissingFile;
                if (!NativeLibrary.TryLoad(Dll, out _lib)) return Link.CannotLoad;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Link.CannotLoad; }
        }
        if (!_open)
        {
            _connected.Reset();
            _state = 0;
            if (Fn<ConnectFn>("CorsairConnect")(_changed, 0) != 0) return Link.Waiting;
            _open = true;
            _connected.Wait(3000);
        }
        return _state switch { 6 => Link.Connected, 4 => Link.Refused, _ => Link.Waiting };
    }

    public List<Device> Devices()
    {
        // CorsairDeviceInfo: type, id[128], serial[128], model[128], ledCount, channelCount
        const int max = 64, size = 396;
        var data = new byte[max * size];
        int all = -1;
        var found = new List<Device>();
        if (Fn<DevicesFn>("CorsairGetDevices")(ref all, max, data, out int count) != 0) return found;
        for (int i = 0; i < Math.Min(count, max); i++)
        {
            var d = data.AsSpan(i * size, size);
            var model = d.Slice(260, 128);
            int end = model.IndexOf((byte)0);
            found.Add(new(Encoding.UTF8.GetString(end < 0 ? model : model[..end]), d.Slice(4, 128).ToArray(), [], [], ""));
        }
        return found.Select(d =>
        {
            var leds = Leds(d.Id);
            var (parts, detail) = Parts(d.Id, leds);
            return d with { Leds = leds, Parts = parts, Detail = detail };
        }).ToList();
    }

    uint[] Leds(byte[] id)
    {
        // CorsairLedPosition: id, 4 byte luft, cx, cy
        const int max = 512, size = 24;
        var positions = new byte[max * size];
        if (Fn<PositionsFn>("CorsairGetLedPositions")(id, max, positions, out int count) != 0) return [];
        return Enumerable.Range(0, Math.Min(count, max)).Select(i => BitConverter.ToUInt32(positions, i * size)).ToArray();
    }

    /// <summary>De øverste 16 bitene i id-en til et lys er gruppen (CorsairLedGroup). DIY-kanalene er kontaktene på en viftekontroller.</summary>
    static int Group(uint led) => (int)(led >> 16);

    static string GroupName(int group) => group switch
    {
        0 => "Taster", 1 => "G-taster", 2 => "Kant", 3 => "Ekstra taster", 11 or 12 or 13 => $"Kanal {group - 10}", _ => $"Del {group + 1}",
    };

    /// <summary>Viftekontrolleren vet hva som sitter på hver kanal, og lysene ligger i samme rekkefølge.</summary>
    (List<Part>, string) Parts(byte[] id, uint[] leds)
    {
        var parts = new List<Part>();
        var detail = new List<string>();
        var groups = leds.GroupBy(Group).OrderBy(g => g.Key).ToList();
        foreach (var g in groups)
        {
            var all = g.Order().ToArray();
            string key = $"{g.Key}", name = GroupName(g.Key);
            int[] counts = [], types = [];
            if (g.Key is >= 11 and <= 13)
            {
                counts = Numbers(id, 12, (uint)(g.Key - 11));
                types = Numbers(id, 13, (uint)(g.Key - 11));
                detail.Add($"{name}: {all.Length} lys, enheter [{string.Join(", ", counts)}], typer [{string.Join(", ", types)}]");
            }
            // Stemmer ikke tallene, ville feil vifte fått fargen. Da er kanalen én del.
            if (counts.Length == 0 || counts.Any(c => c < 0) || counts.Sum() > all.Length || counts.Sum() == 0) { parts.Add(new(key, name, all)); continue; }
            int at = 0;
            var used = new Dictionary<string, int>();
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0) continue;
                string kind = types.ElementAtOrDefault(i) switch
                {
                    >= 1 and <= 6 or 12 => "Vifte", 7 => "Lyslist", 9 => "Pumpe", 10 => "Minne", 11 => "Vannblokk", _ => "Del",
                };
                int n = used[kind] = used.GetValueOrDefault(kind) + 1;
                parts.Add(new($"{key}/{i + 1}", groups.Count > 1 ? $"{name}: {kind.ToLowerInvariant()} {n}" : $"{kind} {n}", all[at..(at + counts[i])]));
                at += counts[i];
            }
            if (at < all.Length) parts.Add(new($"{key}/0", groups.Count > 1 ? $"{name}: resten" : "Resten", all[at..]));
        }
        return (parts, string.Join("; ", detail));
    }

    /// <summary>Leser en liste med heltall (CT_Int32_Array) fra enheten. Tom hvis enheten ikke har den.</summary>
    int[] Numbers(byte[] id, int property, uint index)
    {
        // CorsairProperty: type, 4 byte luft, peker til tallene, antall
        var data = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.Copy(new byte[24], 0, data, 24);
            if (Fn<ReadPropertyFn>("CorsairReadDeviceProperty")(id, property, index, data) != 0) return [];
            var items = Marshal.ReadIntPtr(data, 8);
            int count = Marshal.ReadInt32(data, 16);
            int[] numbers = [];
            if (Marshal.ReadInt32(data) == 17 && items != 0 && count is > 0 and <= 64) Marshal.Copy(items, numbers = new int[count], 0, count);
            Fn<FreePropertyFn>("CorsairFreeProperty")(data);
            return numbers;
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    /// <summary>Lys uten farge (null) får vise det iCUE selv har valgt.</summary>
    public bool Paint(Device device, Func<Part, int?> colorOf)
    {
        // CorsairLedColor: id, r, g, b, a
        var data = new List<byte>(device.Leds.Length * 8);
        foreach (var part in device.Parts)
            if (colorOf(part) is { } c)
                foreach (uint led in part.Leds)
                    data.AddRange([.. BitConverter.GetBytes(led), (byte)(c >> 16), (byte)(c >> 8), (byte)c, 255]);
        return data.Count == 0 || Fn<ColorsFn>("CorsairSetLedColors")(device.Id, data.Count / 8, data.ToArray()) == 0;
    }

    public void Dispose()
    {
        if (!_open) return;
        Fn<DisconnectFn>("CorsairDisconnect")();
        _open = false;
    }

    public static async Task Download(CancellationToken stop)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var zip = await http.GetByteArrayAsync(Url, stop);
        if (Convert.ToHexStringLower(SHA256.HashData(zip)) != ZipSha) throw new InvalidDataException("Kontrollsummen stemmer ikke");
        using var archive = new ZipArchive(new MemoryStream(zip));
        var entry = archive.Entries.First(e => e.Name == Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Dll)!);
        string tmp = Dll + ".tmp";
        entry.ExtractToFile(tmp, true);
        File.Move(tmp, Dll, true);
    }

    static string Sha(Stream s) => Convert.ToHexStringLower(SHA256.HashData(s));
}
