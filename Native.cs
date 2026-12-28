using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LumeWidget;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);

    [DllImport("iphlpapi.dll")] public static extern int GetBestInterface(uint dest, out uint index);

    // PDH com nomes em inglês: funciona em qualquer idioma do Windows
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct PdhValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] public static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] public static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PdhValue value);

    [StructLayout(LayoutKind.Sequential)] public struct NvUtil { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] public struct NvMem { public ulong Total, Free, Used; }
    [DllImport("nvml.dll")] public static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out NvUtil u);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out NvMem m);
    [DllImport("nvml.dll", CharSet = CharSet.Ansi)] public static extern int nvmlDeviceGetName(IntPtr dev, StringBuilder name, uint max);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint milliwatts);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetFanSpeed(IntPtr dev, out uint percent);

    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] public static extern bool GetMonitorInfo(IntPtr m, ref MonitorInfo i);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfoW(uint action, uint size, StringBuilder value, uint flags);
    public static string WallpaperPath() { var s = new StringBuilder(520); SystemParametersInfoW(0x73, 520, s, 0); return s.ToString(); }

    public static string ClassName(IntPtr h) { var s = new StringBuilder(128); GetClassNameW(h, s, 128); return s.ToString(); }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string? title);

    public static bool IsFullscreen(IntPtr h, IntPtr bar)
    {
        // Menu Iniciar, busca e Alt+Tab também ocupam a tela inteira, mas não são tela cheia
        if (ClassName(h) is "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "Shell_TrayWnd") return false;
        var mon = MonitorFromWindow(h, 2);
        if (h == IntPtr.Zero || mon != MonitorFromWindow(bar, 2)) return false;
        var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(h, out var r) && GetMonitorInfo(mon, ref mi)
            && r.Left <= mi.Monitor.Left && r.Top <= mi.Monitor.Top && r.Right >= mi.Monitor.Right && r.Bottom >= mi.Monitor.Bottom;
    }

    // Ícones do Explorer (.exe, .lnk e .url)
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(long size, int flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr ctx, in Guid handler, in Guid iid, out IntPtr o);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    }
    [DllImport("shell32.dll", EntryPoint = "SHCreateItemFromParsingName", CharSet = CharSet.Unicode)]
    static extern int CreateShellItem(string path, IntPtr ctx, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    /// <summary>Nome do aplicativo como aparece no Menu Iniciar.</summary>
    public static string? AppName(string appId) =>
        CreateShellItem(@"shell:AppsFolder\" + appId, IntPtr.Zero, typeof(IShellItem).GUID, out var item) == 0
            && item!.GetDisplayName(0, out var name) == 0 ? name : null;

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    static readonly Dictionary<(string, int), BitmapSource> icons = new();
    public static BitmapSource? ShellIcon(string path, int px)
    {
        if (icons.TryGetValue((path, px), out var known)) return known;
        var icon = LoadIcon(path, px);
        if (icon != null) icons[(path, px)] = icon;
        return icon;
    }

    public static BitmapSource? LoadIcon(string path, int px)
    {
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f);
            if (f.GetImage(((long)px << 32) | (uint)px, 0x4 /* só o ícone */, out var bmp) != 0) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(bmp); }
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
