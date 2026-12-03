using System.Diagnostics;

namespace Glide.Platform;

/// <summary>
/// The apps using the most CPU and memory, for the top bar's hover cards. Read only while one is
/// open: going through every process takes a moment. Processes of the same app add up.
/// </summary>
public sealed class ProcessUsage
{
    private Dictionary<int, (string Name, TimeSpan Time)> lastTimes = [];
    private long lastTimestamp;
    private readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>CPU per app since the last call, as a share of the whole PC (0…100); empty on the first call.</summary>
    public IReadOnlyList<(string App, double Percent)> TopCpu(int count)
    {
        var now = Stopwatch.GetTimestamp();
        var times = new Dictionary<int, (string Name, TimeSpan Time)>();
        var used = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
        var pids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == 0) continue;
                    var time = process.TotalProcessorTime;
                    var name = process.ProcessName;
                    times[process.Id] = (name, time);
                    if (lastTimes.TryGetValue(process.Id, out var last) && last.Name == name && time > last.Time)
                    {
                        used[name] = used.GetValueOrDefault(name) + (time - last.Time);
                        pids.TryAdd(name, process.Id);
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Protected or already gone.
                }
            }
        }
        var elapsed = Stopwatch.GetElapsedTime(lastTimestamp, now);
        var first = lastTimestamp == 0;
        lastTimes = times;
        lastTimestamp = now;
        if (first || elapsed <= TimeSpan.Zero) return [];
        var whole = elapsed.TotalMilliseconds * Environment.ProcessorCount;
        return [.. used.OrderByDescending(p => p.Value).Take(count)
            .Select(p => (Name(p.Key, pids[p.Key]), Math.Min(100, p.Value.TotalMilliseconds / whole * 100)))];
    }

    /// <summary>Memory per app (its working set), largest first.</summary>
    public IReadOnlyList<(string App, long Bytes)> TopMemory(int count)
    {
        var bytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var pids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == 0) continue;
                    var name = process.ProcessName;
                    bytes[name] = bytes.GetValueOrDefault(name) + process.WorkingSet64;
                    pids.TryAdd(name, process.Id);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
            }
        }
        return [.. bytes.OrderByDescending(p => p.Value).Take(count).Select(p => (Name(p.Key, pids[p.Key]), p.Value))];
    }

    /// <summary>The app's own name ("Microsoft Edge") when its executable says, else the process name ("msedge").</summary>
    private string Name(string process, int pid)
    {
        if (names.TryGetValue(process, out var known)) return known;
        if (names.Count > 500) names.Clear();
        var description = Native.AppDescription((uint)pid);
        return names[process] = string.IsNullOrWhiteSpace(description) ? process : description;
    }
}
