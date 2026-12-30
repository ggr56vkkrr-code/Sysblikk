using System.ComponentModel;
using System.Diagnostics;
namespace Puls;

/// <summary>De tre programmene som bruker mest prosessor siden forrige måling. Prosesser med samme navn slås sammen.</summary>
public sealed class TopApps
{
    Dictionary<int, (string Name, TimeSpan Cpu)> _last = [];
    long _at;

    public IReadOnlyList<RunningApp> Read()
    {
        var now = new Dictionary<int, (string Name, TimeSpan Cpu)>();
        var ram = new Dictionary<string, double>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id is 0 or 4) continue; // Idle og System
                    string name = p.ProcessName;
                    ram[name] = ram.GetValueOrDefault(name) + p.WorkingSet64;
                    now[p.Id] = (name, p.TotalProcessorTime);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { } // beskyttet eller nettopp avsluttet

        long at = Environment.TickCount64;
        double ms = (at - _at) * (double)Environment.ProcessorCount;
        var last = _last;
        bool first = _at == 0;
        (_last, _at) = (now, at);
        if (first || ms <= 0) return [];
        return now.Where(p => last.TryGetValue(p.Key, out var l) && l.Name == p.Value.Name)
            .GroupBy(p => p.Value.Name)
            .Select(g => new RunningApp(g.Key,
                Math.Clamp(g.Sum(p => (p.Value.Cpu - last[p.Key].Cpu).TotalMilliseconds) / ms * 100, 0, 100), ram[g.Key]))
            .OrderByDescending(a => a.Cpu).ThenByDescending(a => a.Ram).Take(3).ToList();
    }
}
