using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
namespace Puls;

public record Chip(string Name, double? Load, double? Temp, double? ClockMhz = null, double? Watt = null,
    double? VramUsedMb = null, double? VramTotalMb = null, double? FanRpm = null);
public record RunningApp(string Name, double Cpu, double Ram);
public record Snapshot(Chip? Cpu, Chip? Gpu, double RamUsed, double RamTotal,
    string Drive, double DiskUsed, double DiskTotal, double? Down, double? Up, TimeSpan Uptime, IReadOnlyList<RunningApp>? Apps);

public interface ISensors : IDisposable { Snapshot Read(bool withApps); }

public sealed class WindowsSensors : ISensors
{
    // Hver for seg, slik at en feil i den ene ikke tar med seg den andre.
    readonly List<Computer> _pcs = [];
    long _rx, _tx, _at;
    string _nics = "";
    readonly TopApps _apps = new();

    public WindowsSensors()
    {
        Open(new Computer { IsCpuEnabled = true });
        Open(new Computer { IsGpuEnabled = true });
    }

    void Open(Computer pc)
    {
        try { pc.Open(); _pcs.Add(pc); }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
    }

    public static bool HasDriver => LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;

    public static bool IsAdmin
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public Snapshot Read(bool withApps)
    {
        var hardware = _pcs.SelectMany(p => p.Hardware).ToList();
        foreach (var hw in hardware)
            try { hw.Update(); } catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }

        var cpu = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        // Har maskinen både eget skjermkort og innebygd grafikk, viser vi skjermkortet.
        var gpu = hardware
            .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .OrderBy(h => h.HardwareType == HardwareType.GpuIntel)
            .ThenByDescending(h => Value(h, SensorType.SmallData, "GPU Memory Total") ?? 0)
            .FirstOrDefault();

        var (used, total) = Memory();
        string root = Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } r ? r : "/";
        var drive = new DriveInfo(root);
        var (down, up) = Network();
        return new Snapshot(
            cpu is null ? null : new Chip(cpu.Name, Value(cpu, SensorType.Load, "CPU Total"), CpuTemp(cpu),
                MaxCoreClock(cpu), Positive(Value(cpu, SensorType.Power, "CPU Package", "Package"))),
            gpu is null ? null : new Chip(gpu.Name, Value(gpu, SensorType.Load, "GPU Core", "D3D 3D"),
                Positive(Value(gpu, SensorType.Temperature, "GPU Core", "GPU Package")),
                Positive(Value(gpu, SensorType.Clock, "GPU Core")),
                Positive(Value(gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU Core")),
                Value(gpu, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
                Positive(Value(gpu, SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total")),
                gpu.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Fan)?.Value),
            used, total, root.TrimEnd('\\'), drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize, down, up,
            TimeSpan.FromMilliseconds(Environment.TickCount64), withApps ? _apps.Read() : null);
    }

    static double? CpuTemp(IHardware cpu) =>
        Positive(Value(cpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Core Max"));

    static double? MaxCoreClock(IHardware cpu) => Positive(cpu.Sensors
        .Where(s => s.SensorType == SensorType.Clock && s.Name.Contains("Core") && s.Value is { } v && float.IsFinite(v))
        .Select(s => (double?)s.Value).Max());

    static double? Positive(double? v) => v > 0 ? v : null;

    static double? Value(IHardware h, SensorType type, params string[] names)
    {
        foreach (var n in names)
            if (h.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name == n)?.Value is { } v && float.IsFinite(v))
                return v;
        return null;
    }

    (double?, double?) Network()
    {
        try { return ReadNetwork(); }
        catch (NetworkInformationException) { return (null, null); }
    }

    (double?, double?) ReadNetwork()
    {
        // Bare kort med gateway, ellers telles trafikk dobbelt gjennom virtuelle kort.
        var nics = NetworkInterface.GetAllNetworkInterfaces().Where(n =>
            n.OperationalStatus == OperationalStatus.Up &&
            n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
            n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
        long rx = 0, tx = 0, now = Environment.TickCount64;
        foreach (var n in nics) { var s = n.GetIPStatistics(); rx += s.BytesReceived; tx += s.BytesSent; }
        string ids = string.Join('|', nics.Select(n => n.Id));
        double sec = (now - _at) / 1000.0;
        (double?, double?) result = _at == 0 || ids != _nics || sec <= 0
            ? (null, null) : (Math.Max(0, rx - _rx) / sec, Math.Max(0, tx - _tx) / sec);
        (_rx, _tx, _at, _nics) = (rx, tx, now, ids);
        return result;
    }

    static (double, double) Memory()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref m) ? (m.TotalPhys - m.AvailPhys, m.TotalPhys) : (0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);

    public void Dispose() { foreach (var p in _pcs) p.Close(); }
}

public sealed class DemoSensors : ISensors
{
    int _t;
    public Snapshot Read(bool withApps)
    {
        _t++;
        double cpu = 28 + 14 * Math.Sin(_t / 5.0) + 9 * Math.Sin(_t / 1.7);
        double gpu = 62 + 18 * Math.Sin(_t / 9.0) + 5 * Math.Sin(_t / 1.3);
        const double g = 1L << 30;
        return new Snapshot(new Chip("Demo-prosessor", cpu, 54, 4850, 65), new Chip("Demo-skjermkort", gpu, 83, 2520, 210, 6240, 12288, 1450),
            11.4 * g, 32 * g, "C:", 412 * g, 931 * g, 4.2e6, 3.1e5, TimeSpan.FromHours(27.4),
            withApps ? [new RunningApp("spill", 31, 6.2 * g), new RunningApp("nettleser", 9, 2.1 * g), new RunningApp("musikk", 2, 0.3 * g)] : null);
    }
    public void Dispose() { }
}
