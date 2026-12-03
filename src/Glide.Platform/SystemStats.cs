using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Glide.Platform;

/// <summary>
/// CPU, memory, GPU, disk, network and battery figures for the top bar. Rates (CPU, GPU, network
/// speed) are measured between two calls to <see cref="Sample"/>, so the first call has none.
/// </summary>
public sealed class SystemStats : IDisposable
{
    /// <summary>One reading. Percentages are 0…100; null where there's nothing to show (no battery, no GPU counter, first sample).</summary>
    public sealed record Reading(double? Cpu, double? Memory, double? Gpu, double? Disk, Connection? Network, BatteryState? Battery);

    /// <summary>The main connection and its speed in bytes per second; <c>Kind</c> null means offline.</summary>
    public sealed record Connection(NetworkInterfaceType? Kind, double? DownloadRate, double? UploadRate);

    public sealed record BatteryState(int Percent, bool Charging);

    private ulong lastIdle, lastKernel, lastUser;
    private (long Received, long Sent, long Ticks)? lastTraffic;
    private nint gpuQuery, gpuCounter;
    private bool gpuTried;

    /// <summary>Reads what's asked for; the rest stay null.</summary>
    public Reading Sample(bool cpu = true, bool memory = true, bool gpu = false, bool disk = false, bool network = false, bool battery = false) =>
        new(cpu ? Cpu() : null, memory ? Memory() : null, gpu ? Gpu() : null, disk ? Disk() : null, network ? Network() : null, battery ? Battery() : null);

    private double? Cpu()
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime)) return null;
        ulong idle = Ticks(idleTime), kernel = Ticks(kernelTime), user = Ticks(userTime);
        var first = lastKernel == 0 && lastUser == 0;
        // Kernel time includes idle time.
        var total = (kernel - lastKernel) + (user - lastUser);
        var idleDelta = idle - lastIdle;
        (lastIdle, lastKernel, lastUser) = (idle, kernel, user);
        if (first || total == 0) return null;
        return Math.Clamp(100.0 * (total - idleDelta) / total, 0, 100);
    }

    private static double? Memory()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? status.dwMemoryLoad : null;
    }

    /// <summary>Space used on the drive Windows is on.</summary>
    private static double? Disk()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            return drive.TotalSize > 0 ? 100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The busiest moment of the 3D engines, as Task Manager's GPU figure, from the "GPU Engine" performance counters.</summary>
    private double? Gpu()
    {
        if (!gpuTried)
        {
            gpuTried = true;
            if (PdhOpenQuery(null, 0, out gpuQuery) != 0 || PdhAddEnglishCounter(gpuQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out gpuCounter) != 0)
            {
                Log.Info("No GPU counters; the top bar can't show the GPU");
                Close();
                return null;
            }
            PdhCollectQueryData(gpuQuery);
            return null;
        }
        if (gpuQuery == 0 || PdhCollectQueryData(gpuQuery) != 0) return null;
        uint size = 0;
        if (PdhGetFormattedCounterArray(gpuCounter, PDH_FMT_DOUBLE, ref size, out _, 0) != PDH_MORE_DATA || size == 0) return 0;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(gpuCounter, PDH_FMT_DOUBLE, ref size, out var count, buffer) != 0) return null;
            // PDH_FMT_COUNTERVALUE_ITEM_W on 64-bit: name pointer (8), status (4), padding (4), double (8).
            const int itemSize = 24;
            var total = 0.0;
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * itemSize;
                if (Marshal.ReadInt32(item, 8) != 0) continue;
                total += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
            }
            return Math.Clamp(total, 0, 100);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private Connection Network()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return new Connection(null, null, null);
        }
        var up = interfaces.Where(n => n.OperationalStatus == OperationalStatus.Up
                                       && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).ToList();
        // The one with a gateway is the way out; Wi-Fi before cable when both are.
        var main = up.Where(n => SafeHasGateway(n)).OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1).FirstOrDefault();
        long received = 0, sent = 0;
        foreach (var n in up)
        {
            try
            {
                var statistics = n.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
            catch (NetworkInformationException)
            {
            }
        }
        var now = Environment.TickCount64;
        double? down = null, upRate = null;
        if (lastTraffic is var (lastReceived, lastSent, lastTicks) && now > lastTicks && received >= lastReceived && sent >= lastSent)
        {
            var seconds = (now - lastTicks) / 1000.0;
            down = (received - lastReceived) / seconds;
            upRate = (sent - lastSent) / seconds;
        }
        lastTraffic = (received, sent, now);
        return new Connection(main?.NetworkInterfaceType, down, upRate);
    }

    private static bool SafeHasGateway(NetworkInterface n)
    {
        try
        {
            return n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static BatteryState? Battery()
    {
        // BatteryFlag 128: no battery; 255: unknown. BatteryLifePercent 255: unknown.
        if (!GetSystemPowerStatus(out var status) || status.BatteryFlag is 128 or 255 || status.BatteryLifePercent > 100) return null;
        return new BatteryState(status.BatteryLifePercent, status.ACLineStatus == 1);
    }

    private static ulong Ticks(FILETIME time) => ((ulong)time.dwHighDateTime << 32) | time.dwLowDateTime;

    private void Close()
    {
        if (gpuQuery != 0) PdhCloseQuery(gpuQuery);
        gpuQuery = 0;
        gpuCounter = 0;
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
