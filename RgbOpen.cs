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

    /// <summary>Kontakter for lysstriper, der bare brukeren vet hvor mange lys som er koblet til.</summary>
    public static bool HasEmptyZone(Device d) => d.Zones.Any(z => z.LedCount == 0 && z.LedsMax > 0);

    /// <summary>Enheten lagrer hver endring i sitt eget minne, som slites. Da venter vi til brukeren har valgt ferdig.</summary>
    public static bool IsSlow(Device d) => ModeFor(d) is { } m && (m.ColorMode == ColorMode.ModeSpecific || ((int)m.Flags & AutomaticSave) != 0);

    readonly HashSet<int> _modeSet = [];

    public void ForgetModes() => _modeSet.Clear();

    public bool Paint(Device d, byte r, byte g, byte b)
    {
        if (_client is null || ModeFor(d) is not { } mode) return false;
        var color = new Color(r, g, b);
        try
        {
            if (mode.ColorMode == ColorMode.ModeSpecific)
            {
                int n = (int)Math.Max(1, Math.Max(mode.ColorMin, (uint)mode.Colors.Length));
                _client.UpdateMode(d.Index, mode.Index, colors: Enumerable.Repeat(color, n).ToArray());
                return true;
            }
            if (_modeSet.Add(d.Index)) _client.UpdateMode(d.Index, mode.Index);
            if (d.Leds.Length > 0) _client.UpdateLeds(d.Index, Enumerable.Repeat(color, d.Leds.Length).ToArray());
            return true;
        }
        catch (ArgumentException) { return false; }
        catch (Exception e) when (IsLost(e)) { Dispose(); return false; }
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
