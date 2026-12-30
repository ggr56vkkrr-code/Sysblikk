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

    public record Device(string Name, byte[] Id, int Leds);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void StateChanged(IntPtr context, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ConnectFn(StateChanged changed, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DisconnectFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DevicesFn(ref int typeMask, int max, [Out] byte[] devices, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PositionsFn(byte[] id, int max, [Out] byte[] positions, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ColorsFn(byte[] id, int count, byte[] colors);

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
            found.Add(new(Encoding.UTF8.GetString(end < 0 ? model : model[..end]), d.Slice(4, 128).ToArray(), BitConverter.ToInt32(d[388..])));
        }
        return found;
    }

    public bool Paint(Device device, byte r, byte g, byte b)
    {
        // CorsairLedPosition: id, 4 byte luft, cx, cy. CorsairLedColor: id, r, g, b, a.
        const int max = 512, size = 24;
        var positions = new byte[max * size];
        if (Fn<PositionsFn>("CorsairGetLedPositions")(device.Id, max, positions, out int count) != 0) return false;
        count = Math.Min(count, max);
        if (count == 0) return true;
        var colors = new byte[count * 8];
        for (int i = 0; i < count; i++)
        {
            positions.AsSpan(i * size, 4).CopyTo(colors.AsSpan(i * 8));
            (colors[i * 8 + 4], colors[i * 8 + 5], colors[i * 8 + 6], colors[i * 8 + 7]) = (r, g, b, 255);
        }
        return Fn<ColorsFn>("CorsairSetLedColors")(device.Id, count, colors) == 0;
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
