using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DeskControl;

/// <summary>Processes sharing an executable name, combined. Cpu is a 0-100 share of the whole machine.</summary>
public sealed record AppUsage(string Name, double Cpu, long MemoryBytes);

/// <summary>Null means the value is unavailable or needs a second sample.</summary>
public sealed record SystemSnapshot(
    double? Cpu,
    long MemoryUsed,
    long MemoryTotal,
    string DriveName,
    long? DiskFree,
    long? DiskTotal,
    double? DownloadBytesPerSecond,
    double? UploadBytesPerSecond,
    int? BatteryPercent,
    bool Charging,
    TimeSpan Uptime,
    IReadOnlyList<AppUsage> TopCpu,
    IReadOnlyList<AppUsage> TopMemory);

public interface ISystemMonitor
{
    /// <summary>
    /// Samples off-thread and reports on the caller's context until cancelled. Cancellation ends the task normally.
    /// </summary>
    Task RunAsync(Action<SystemSnapshot> report, CancellationToken cancellation);
}

public sealed class SystemMonitor : ISystemMonitor
{
    private const int TopCount = 3;

    public async Task RunAsync(Action<SystemSnapshot> report, CancellationToken cancellation)
    {
        var sampler = new SystemSampler();
        // Rates need two readings, so take the second one early.
        var delay = TimeSpan.FromMilliseconds(400);
        while (!cancellation.IsCancellationRequested)
        {
            SystemSnapshot? snapshot = null;
            try { snapshot = await Task.Run(() => sampler.Sample(TopCount)); }
            catch (Exception ex) { Trace.WriteLine($"System sample failed: {ex.Message}"); }

            if (cancellation.IsCancellationRequested) return;
            if (snapshot is not null) report(snapshot);

            try { await Task.Delay(delay, cancellation); }
            catch (OperationCanceledException) { return; }
            delay = TimeSpan.FromSeconds(1);
        }
    }
}

internal readonly record struct ProcessKey(long Id, long Created);
internal readonly record struct ProcessReading(string Name, long CpuTicks, long MemoryBytes);

/// <summary>Holds the previous readings needed for rates. Not safe for concurrent calls.</summary>
internal sealed class SystemSampler
{
    private (long Idle, long Total)? _cpu;
    private Dictionary<ProcessKey, ProcessReading> _processes = new();
    private Dictionary<string, (long Received, long Sent)>? _network;
    private long _networkTimestamp;

    public SystemSnapshot Sample(int topCount)
    {
        var cpu = ReadCpu();
        long totalTicks = cpu is { } now && _cpu is { } before ? now.Total - before.Total : 0;
        double? cpuPercent = totalTicks > 0
            ? Math.Clamp(100.0 * (totalTicks - (cpu!.Value.Idle - _cpu!.Value.Idle)) / totalTicks, 0, 100)
            : null;
        _cpu = cpu;

        var processes = ReadProcesses();
        var apps = GroupApps(_processes, processes, totalTicks);
        _processes = processes;

        var memory = ReadMemory();
        var (down, up) = ReadNetwork();
        var (drive, free, size) = ReadDisk();
        var (battery, charging) = ReadBattery();

        return new SystemSnapshot(
            cpuPercent, memory.Used, memory.Total, drive, free, size, down, up, battery, charging,
            TimeSpan.FromMilliseconds(Environment.TickCount64),
            apps.Where(a => a.Cpu >= 0.05).OrderByDescending(a => a.Cpu).Take(topCount).ToList(),
            apps.OrderByDescending(a => a.MemoryBytes).Take(topCount).ToList());
    }

    internal static List<AppUsage> GroupApps(
        IReadOnlyDictionary<ProcessKey, ProcessReading> previous,
        IReadOnlyDictionary<ProcessKey, ProcessReading> current,
        long totalTicks)
    {
        return current
            // Windows' own compressed memory store, which is not an app.
            .Where(p => p.Value.Name != "Memory Compression")
            .GroupBy(p => p.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                // A process first seen now has no baseline, so it counts from the next sample.
                long ticks = group.Sum(p => previous.TryGetValue(p.Key, out var old)
                    ? Math.Max(0, p.Value.CpuTicks - old.CpuTicks)
                    : 0);
                double cpu = totalTicks > 0 ? Math.Clamp(100.0 * ticks / totalTicks, 0, 100) : 0;
                return new AppUsage(group.Key, cpu, group.Sum(p => p.Value.MemoryBytes));
            })
            .ToList();
    }

    private static (long Idle, long Total)? ReadCpu() =>
        // Kernel time includes idle time.
        GetSystemTimes(out long idle, out long kernel, out long user) ? (idle, kernel + user) : null;

    private static (long Used, long Total) ReadMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status)
            ? ((long)(status.TotalPhysical - status.AvailablePhysical), (long)status.TotalPhysical)
            : (0, 0);
    }

    private static (string Name, long? Free, long? Total) ReadDisk()
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        string name = root.TrimEnd('\\');
        try
        {
            var drive = new DriveInfo(root);
            return (name, drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (name, null, null);
        }
    }

    private static (int? Percent, bool Charging) ReadBattery()
    {
        const byte ChargingFlag = 8, NoBatteryFlag = 128, Unknown = 255;
        if (!GetSystemPowerStatus(out var status) ||
            status.BatteryFlag == Unknown ||
            (status.BatteryFlag & NoBatteryFlag) != 0 ||
            status.BatteryLifePercent > 100)
            return (null, false);
        return (status.BatteryLifePercent, (status.BatteryFlag & ChargingFlag) != 0);
    }

    private (double? Down, double? Up) ReadNetwork()
    {
        long timestamp = Stopwatch.GetTimestamp();
        var current = new Dictionary<string, (long Received, long Sent)>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                try
                {
                    // Only routed adapters, so virtual switches do not count the same traffic twice.
                    if (adapter.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    var stats = adapter.GetIPStatistics();
                    current[adapter.Id] = (stats.BytesReceived, stats.BytesSent);
                }
                catch (NetworkInformationException)
                {
                    // The adapter disappeared during enumeration.
                }
            }
        }
        catch (NetworkInformationException)
        {
            _network = null;
            return (null, null);
        }

        var previous = _network;
        double seconds = Stopwatch.GetElapsedTime(_networkTimestamp, timestamp).TotalSeconds;
        _network = current;
        _networkTimestamp = timestamp;
        if (previous is null || current.Count == 0 || seconds <= 0) return (null, null);

        long received = 0, sent = 0;
        foreach (var (id, value) in current)
        {
            if (!previous.TryGetValue(id, out var old)) continue;
            received += Math.Max(0, value.Received - old.Received);
            sent += Math.Max(0, value.Sent - old.Sent);
        }
        return (received / seconds, sent / seconds);
    }

    /// <summary>
    /// Reads every process in one call without opening handles, so elevated and system processes are included
    /// for a standard user. Memory is the private working set, as in Task Manager.
    /// </summary>
    private static Dictionary<ProcessKey, ProcessReading> ReadProcesses()
    {
        const int SystemProcessInformation = 5;
        const int LengthMismatch = unchecked((int)0xC0000004);
        var result = new Dictionary<ProcessKey, ProcessReading>();
        // Offsets below are for the 64-bit SYSTEM_PROCESS_INFORMATION layout.
        if (IntPtr.Size != 8) return result;

        int size = 1 << 20;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                int status = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out int needed);
                if (status == LengthMismatch)
                {
                    size = Math.Max(size * 2, needed + (64 << 10));
                    continue;
                }
                if (status != 0) return result;

                IntPtr entry = buffer;
                while (true)
                {
                    long id = Marshal.ReadInt64(entry, 80);
                    // Process 0 is idle time.
                    if (id != 0)
                    {
                        int nameBytes = (ushort)Marshal.ReadInt16(entry, 56);
                        IntPtr namePointer = Marshal.ReadIntPtr(entry, 64);
                        string name = namePointer == IntPtr.Zero || nameBytes == 0
                            ? "System"
                            : Marshal.PtrToStringUni(namePointer, nameBytes / 2);
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                        result[new ProcessKey(id, Marshal.ReadInt64(entry, 32))] = new ProcessReading(
                            name,
                            Marshal.ReadInt64(entry, 40) + Marshal.ReadInt64(entry, 48),
                            Marshal.ReadInt64(entry, 8));
                    }

                    int next = Marshal.ReadInt32(entry);
                    if (next == 0) return result;
                    entry += next;
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
        public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int needed);
}
