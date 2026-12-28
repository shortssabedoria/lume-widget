using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace LumeWidget;

public record DiskInfo(double? Used, double? Read, double? Write, double? Free, double? Total, string? Label);
public record NetInfo(string Name, string? Ip, double LinkSpeed, double Received, double Sent);

/// <summary>Uma leitura de todos os sensores. Null = indisponível (a barra mostra "--").</summary>
public record Snapshot
{
    public double? Cpu, Gpu, GpuTemp, VramUsed, Ram, RamUsed, Down, Up;
    public Dictionary<string, DiskInfo> Disks = new();
    // Só para os cards
    public string? CpuName, GpuName;
    public double? CpuGhz, GpuWatts, GpuMhz, GpuFan, VramTotal, RamTotal;
    public NetInfo? Net;
}

/// <summary>Lê os sensores uma vez por segundo, fora da thread da interface.</summary>
public sealed class Sensors : IDisposable
{
    public event Action<Snapshot>? Updated;
    readonly ConcurrentDictionary<string, byte> drives = new();
    readonly ManualResetEventSlim stop = new();
    readonly Thread thread;

    IntPtr query, cpu, cpuSpeed, gpu;
    string? cpuName, gpuName, nicIp;
    double cpuBaseGhz;
    readonly Dictionary<string, (IntPtr Read, IntPtr Write)> disks = new();
    NetworkInterface? nic;
    long lastRx, lastTx, lastNetTime;
    int tick;

    public Sensors() => thread = new Thread(Loop) { IsBackground = true, Name = "Sensores" };
    public void Start() => thread.Start();
    public void WatchDrive(string d) => drives.TryAdd(d, 0);
    public void Dispose() { stop.Set(); }

    void Loop()
    {
        if (Native.PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) query = IntPtr.Zero;
        cpu = Counter(@"\Processor Information(_Total)\% Processor Utility");
        cpuSpeed = Counter(@"\Processor Information(_Total)\% Processor Performance");
        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            cpuName = (k?.GetValue("ProcessorNameString") as string)?.Trim();
            cpuBaseGhz = k?.GetValue("~MHz") is int mhz ? mhz / 1000.0 : 0;
        }
        try
        {
            if (Native.nvmlInit_v2() != 0 || Native.nvmlDeviceGetHandleByIndex_v2(0, out gpu) != 0) gpu = IntPtr.Zero;
            var name = new System.Text.StringBuilder(96);
            if (gpu != IntPtr.Zero && Native.nvmlDeviceGetName(gpu, name, 96) == 0) gpuName = name.ToString();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { gpu = IntPtr.Zero; }

        do
        {
            try { Updated?.Invoke(Read()); }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); } // uma leitura ruim não derruba a barra
        } while (!stop.Wait(1000));
    }

    IntPtr Counter(string path) =>
        query != IntPtr.Zero && Native.PdhAddEnglishCounterW(query, path, IntPtr.Zero, out var c) == 0 ? c : IntPtr.Zero;

    static double? Value(IntPtr c) =>
        c != IntPtr.Zero && Native.PdhGetFormattedCounterValue(c, 0x200, IntPtr.Zero, out var v) == 0 && v.Status <= 1 ? v.Value : null;

    Snapshot Read()
    {
        foreach (var d in drives.Keys)
            if (!disks.ContainsKey(d))
                disks[d] = (Counter($@"\LogicalDisk({d})\Disk Read Bytes/sec"), Counter($@"\LogicalDisk({d})\Disk Write Bytes/sec"));
        if (query != IntPtr.Zero) Native.PdhCollectQueryData(query);

        var s = new Snapshot { CpuName = cpuName, GpuName = gpuName };
        if (Value(cpuSpeed) is { } perf && cpuBaseGhz > 0) s.CpuGhz = cpuBaseGhz * perf / 100;
        if (Value(cpu) is { } u) s.Cpu = Math.Clamp(u, 0, 100);

        var m = new Native.MemoryStatus { Length = (uint)Marshal.SizeOf<Native.MemoryStatus>() };
        if (Native.GlobalMemoryStatusEx(ref m))
        {
            s.RamUsed = m.TotalPhys - m.AvailPhys;
            s.RamTotal = m.TotalPhys;
            s.Ram = 100.0 * (m.TotalPhys - m.AvailPhys) / m.TotalPhys;
        }

        if (gpu != IntPtr.Zero)
        {
            if (Native.nvmlDeviceGetUtilizationRates(gpu, out var util) == 0) s.Gpu = util.Gpu;
            if (Native.nvmlDeviceGetTemperature(gpu, 0, out var t) == 0) s.GpuTemp = t;
            if (Native.nvmlDeviceGetMemoryInfo(gpu, out var mem) == 0) (s.VramUsed, s.VramTotal) = (mem.Used, mem.Total);
            if (Native.nvmlDeviceGetPowerUsage(gpu, out var mw) == 0) s.GpuWatts = mw / 1000.0;
            if (Native.nvmlDeviceGetClockInfo(gpu, 0, out var mhz) == 0) s.GpuMhz = mhz;
            if (Native.nvmlDeviceGetFanSpeed(gpu, out var fan) == 0) s.GpuFan = fan;
        }

        foreach (var (d, c) in disks) s.Disks[d] = Disk(d, Value(c.Read), Value(c.Write));
        ReadNetwork(s);
        return s;
    }

    static DiskInfo Disk(string d, double? read, double? write)
    {
        try
        {
            var i = new DriveInfo(d);
            if (i.IsReady) return new DiskInfo(100.0 * (i.TotalSize - i.TotalFreeSpace) / i.TotalSize, read, write, i.TotalFreeSpace, i.TotalSize, i.VolumeLabel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new DiskInfo(null, read, write, null, null, null);
    }

    void ReadNetwork(Snapshot s)
    {
        // Só a placa que leva à internet; ignora VirtualBox e afins. Reconfere a cada 5 s.
        if (tick++ % 5 == 0)
        {
            NetworkInterface? best = null;
            if (Native.GetBestInterface(0x08080808, out var index) == 0)
                best = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                    n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GetIPv4Properties()?.Index == index);
            if (best?.Id != nic?.Id) lastNetTime = 0;
            nic = best;
            nicIp = nic?.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString();
        }
        if (nic == null) return;
        try
        {
            var st = nic.GetIPStatistics();
            var now = Environment.TickCount64;
            if (lastNetTime != 0 && now > lastNetTime)
            {
                var sec = (now - lastNetTime) / 1000.0;
                s.Down = Math.Max(0, st.BytesReceived - lastRx) / sec;
                s.Up = Math.Max(0, st.BytesSent - lastTx) / sec;
            }
            s.Net = new NetInfo(nic.Name, nicIp, nic.Speed, st.BytesReceived, st.BytesSent);
            (lastRx, lastTx, lastNetTime) = (st.BytesReceived, st.BytesSent, now);
        }
        catch (NetworkInformationException) { nic = null; lastNetTime = 0; }
    }
}
