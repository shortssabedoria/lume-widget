using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace LumeWidget;

public record AudioOutput(string Id, string Name);

/// <summary>Volume e saída de som padrão do Windows. Usar só na thread da interface.</summary>
public static class Audio
{
    static readonly IMMDeviceEnumerator devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
    static readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    static readonly Callback callback = new();
    static IAudioEndpointVolume? volume;
    static Guid context = Guid.NewGuid();

    public static event Action? Changed;
    public static string? CurrentId { get; private set; }
    public static string? CurrentName { get; private set; }

    /// <summary>De 0 a 100. Null = nenhuma saída de som.</summary>
    public static double? Level
    {
        get => Try(v => { v.GetMasterVolumeLevelScalar(out var x); return (double?)(x * 100); });
        set { if (value is { } x) Try(v => { v.SetMasterVolumeLevelScalar((float)(Math.Clamp(x, 0, 100) / 100), ref context); return true; }); }
    }

    public static bool Muted
    {
        get => Try(v => { v.GetMute(out var m); return m; });
        set => Try(v => { v.SetMute(value, ref context); return true; });
    }

    static T? Try<T>(Func<IAudioEndpointVolume, T> f)
    {
        try { return volume == null ? default : f(volume); }
        catch (COMException) { return default; } // o aparelho acabou de ser desconectado; Refresh pega o próximo
    }

    /// <summary>Confere se a saída padrão mudou (fone conectado, troca feita no Windows etc.).</summary>
    public static void Refresh()
    {
        string? id = null;
        IMMDevice? device = null;
        try { devices.GetDefaultAudioEndpoint(0, 1, out device); device.GetId(out id); }
        catch (COMException) { }
        if (id == CurrentId) return;
        try { volume?.UnregisterControlChangeNotify(callback); } catch (COMException) { }
        (CurrentId, CurrentName, volume) = (id, null, null);
        if (device != null)
        {
            try
            {
                CurrentName = Name(device);
                var iid = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref iid, 23, IntPtr.Zero, out var o);
                volume = (IAudioEndpointVolume)o;
                volume.RegisterControlChangeNotify(callback);
            }
            catch (COMException) { CurrentId = null; } // tenta de novo na próxima conferência
        }
        Changed?.Invoke();
    }

    public static List<AudioOutput> Outputs()
    {
        var list = new List<AudioOutput>();
        try
        {
            devices.EnumAudioEndpoints(0, 1, out var all);
            all.GetCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                all.Item(i, out var d);
                d.GetId(out var id);
                list.Add(new AudioOutput(id, Name(d)));
            }
        }
        catch (COMException) { }
        return list;
    }

    static string Name(IMMDevice d)
    {
        d.OpenPropertyStore(0, out var store);
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        store.GetValue(ref key, out var v);
        try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Pointer) ?? "Saída de som" : "Saída de som"; }
        finally { PropVariantClear(ref v); }
    }

    /// <summary>Troca a saída padrão. A saída de comunicação (chamadas) fica como está.</summary>
    public static void Select(string id)
    {
        try
        {
            // Interface não documentada, a mesma usada há anos pelos programas que trocam a saída de som
            var policy = (IPolicyConfig)new PolicyConfigClient();
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, 0));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, 1));
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            MessageBox.Show("Não consegui trocar a saída de som:\n" + e.Message, "Lume Widget");
        }
        Refresh();
    }

    sealed class Callback : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data) { ui.BeginInvoke(() => Changed?.Invoke()); return 0; }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint state, out IMMDeviceCollection all);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { void GetCount(out uint n); void Item(uint i, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, uint context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(uint access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out PropertyKey key); void GetValue(ref PropertyKey key, out PropVariant v); }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IAudioEndpointVolumeCallback c);
        void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback c);
        void GetChannelCount(out uint n);
        void SetMasterVolumeLevel(float db, ref Guid context);
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint ch, float db, ref Guid context);
        void SetChannelVolumeLevelScalar(uint ch, float level, ref Guid context);
        void GetChannelVolumeLevel(uint ch, out float db);
        void GetChannelVolumeLevelScalar(uint ch, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        // Dez métodos que não usamos; só ocupam o lugar deles na tabela
        void M1(); void M2(); void M3(); void M4(); void M5(); void M6(); void M7(); void M8(); void M9(); void M10();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
