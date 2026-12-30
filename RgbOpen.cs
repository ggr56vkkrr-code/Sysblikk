using System.Net.Sockets;
using OpenRGB.NET;
namespace Puls;

/// <summary>Styrer utstyr gjennom OpenRGB, som må kjøre med «SDK Server» slått på. Snakker bare med denne PC-en.</summary>
public sealed class RgbOpen : IDisposable
{
    const int AutomaticSave = 1 << 9; // MODE_FLAG_AUTOMATIC_SAVE, mangler i biblioteket

    OpenRgbClient? _client;
    int _count;
    volatile bool _changed;

    public Device[] Devices { get; private set; } = [];
    /// <summary>null når OpenRGB er eldre enn 1.0.</summary>
    public RgbOpenSettings.Info? Info { get; private set; }

    /// <summary>Kobler til hvis det trengs. fresh er true når listen er lest på nytt, og fargen derfor må settes igjen.</summary>
    public bool Refresh(out bool fresh)
    {
        fresh = false;
        try
        {
            if (_client is null)
            {
                _client = new OpenRgbClient(name: App.DisplayName, autoConnect: false);
                _client.DeviceListUpdated += (_, _) => _changed = true;
                _client.Connect();
                _changed = true;
            }
            // Spørringen viser også om OpenRGB fortsatt svarer.
            int count = _client.GetControllerCount();
            if (!_changed && count == _count) return true;
            _changed = false;
            Devices = _client.GetAllControllerData();
            _count = Devices.Length;
            Info = RgbOpenSettings.Read();
            fresh = true;
            return true;
        }
        catch (Exception e) when (IsLost(e)) { Dispose(); return false; }
    }

    /// <summary>Fargen settes per lys der det går. Ellers brukes en fast farge for hele enheten.</summary>
    static Mode? ModeFor(Device d) => new[] { "Direct", "Custom", "Static" }
        .Select(n => d.Modes.FirstOrDefault(m => m.Name == n && m.ColorMode is (ColorMode.PerLed or ColorMode.ModeSpecific)))
        .FirstOrDefault(m => m is not null);

    public static bool CanPaint(Device d) => ModeFor(d) is { } m && (m.ColorMode == ColorMode.ModeSpecific || d.Leds.Length > 0);

    /// <summary>Kontakter for lysstriper og vifter, der bare brukeren vet hvor mange lys som er koblet til.</summary>
    public static bool IsConnector(Zone z) => z.LedsMax > z.LedsMin;

    /// <summary>Enheten lagrer hver endring i sitt eget minne, som slites. Da venter vi til brukeren har valgt ferdig.</summary>
    public static bool IsSlow(Device d) => ModeFor(d) is { } m && (m.ColorMode == ColorMode.ModeSpecific || ((int)m.Flags & AutomaticSave) != 0);

    readonly HashSet<int> _modeSet = [];

    public void ForgetModes() => _modeSet.Clear();

    /// <summary>Har enheten bare én farge, spørres det om sone null.</summary>
    public static bool HasOneColor(Device d) => ModeFor(d) is { ColorMode: ColorMode.ModeSpecific };

    /// <summary>colorOf får sonen, eller null for hele enheten. Lys som ikke har fått noen farge, beholder den de har.</summary>
    public bool Paint(Device d, Func<Zone?, int?> colorOf)
    {
        if (_client is null || ModeFor(d) is not { } mode) return false;
        static Color Rgb(int c) => new((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        try
        {
            if (mode.ColorMode == ColorMode.ModeSpecific)
            {
                if (colorOf(null) is not { } one) return true;
                int n = (int)Math.Max(1, Math.Max(mode.ColorMin, (uint)mode.Colors.Length));
                _client.UpdateMode(d.Index, mode.Index, colors: Enumerable.Repeat(Rgb(one), n).ToArray());
                return true;
            }
            var colors = new Color[d.Leds.Length];
            d.Colors.AsSpan(0, Math.Min(d.Colors.Length, colors.Length)).CopyTo(colors);
            bool any = false;
            int at = 0;
            foreach (var zone in d.Zones)
            {
                int end = Math.Min(colors.Length, at + (int)zone.LedCount);
                if (colorOf(zone) is { } c && end > at) { colors.AsSpan(at, end - at).Fill(Rgb(c)); any = true; }
                at = end;
            }
            if (!any) return true;
            if (_modeSet.Add(d.Index)) _client.UpdateMode(d.Index, mode.Index);
            _client.UpdateLeds(d.Index, colors);
            return true;
        }
        catch (Exception e) when (IsLost(e)) { Dispose(); return false; }
    }

    /// <summary>Ber OpenRGB lete etter utstyr på nytt. Biblioteket mangler dette (NET_PACKET_ID_REQUEST_RESCAN_DEVICES, fra versjon 1.0).</summary>
    public static void Detect()
    {
        try
        {
            using var tcp = new TcpClient();
            if (!tcp.ConnectAsync(System.Net.IPAddress.Loopback, 6742).Wait(1000)) return;
            // Hodet: «ORGB», enhet 0, pakke 140, ingen data
            tcp.GetStream().Write([.. "ORGB"u8, 0, 0, 0, 0, 140, 0, 0, 0, 0, 0, 0, 0]);
            Thread.Sleep(200); // la tjeneren lese den før vi kobler fra
        }
        catch (Exception e) when (IsLost(e)) { }
    }

    /// <summary>OpenRGB lagrer antallet selv, så det trengs bare én gang.</summary>
    public void Resize(int device, int zone, int leds)
    {
        try { _client?.ResizeZone(device, zone, leds); _changed = true; }
        catch (Exception e) when (IsLost(e)) { Dispose(); }
    }

    // Biblioteket kaster ulike feil når OpenRGB lukkes midt i, også når svaret ikke kan leses.
    static bool IsLost(Exception e) => e is SocketException or IOException or TimeoutException or OperationCanceledException
        or ObjectDisposedException or InvalidOperationException or AggregateException or ArgumentException or NotSupportedException;

    public void Dispose()
    {
        try { _client?.Dispose(); } catch (Exception e) when (IsLost(e)) { }
        _client = null;
        Devices = [];
        _count = 0;
        _modeSet.Clear();
    }
}
