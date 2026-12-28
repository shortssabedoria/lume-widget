using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Windows.Gaming.Input;

namespace LumeWidget;

/// <summary>Kind: "controle" ou "headset". Percent null = só há um nível aproximado, em Level; os dois null = ligado, sem informar a bateria.</summary>
public record Battery(string Kind, string Name, int? Percent, string? Level, bool Charging);

/// <summary>
/// Bateria de controles (Windows) e headsets Logitech (G HUB). Só entram aparelhos ligados.
/// O G HUB é a fonte do headset porque o aparelho só informa a tensão, e a conversão em % depende do modelo.
/// </summary>
public static class Batteries
{
    static readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    static readonly SemaphoreSlim wake = new(0, 1);
#if TESTE
    const int Seconds = 1;
#else
    const int Seconds = 15;
#endif
    static bool started;
    static List<Battery> headsets = new();
    static int failures;

    public static event Action? Changed;
    public static IReadOnlyList<Battery> Current { get; private set; } = [];

    public static void Start()
    {
        if (started) return;
        started = true;
        Task.Run(async () =>
        {
            try
            {
                RawGameController.RawGameControllerAdded += (_, _) => Wake();
                RawGameController.RawGameControllerRemoved += (_, _) => Wake();
            }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
            while (true)
            {
                var now = await Read();
                _ = ui.BeginInvoke(() =>
                {
                    if (now.SequenceEqual(Current)) return;
                    Current = now;
                    Changed?.Invoke();
                });
                await wake.WaitAsync(TimeSpan.FromSeconds(Seconds));
            }
        });
    }

    static void Wake()
    {
        try { wake.Release(); } catch (SemaphoreFullException) { }
    }

    static async Task<List<Battery>> Read()
    {
#if TESTE
        var fake = Path.Combine(Path.GetDirectoryName(Config.FilePath)!, "baterias.json");
        if (File.Exists(fake)) return JsonSerializer.Deserialize<List<Battery>>(File.ReadAllText(fake))!;
#endif
        try { headsets = await Logitech(); failures = 0; }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (++failures >= 3) headsets = new(); // uma falha isolada não faz o widget piscar
        }
        return [.. Controllers(), .. headsets];
    }

    static List<Battery> Controllers()
    {
        var list = new List<Battery>();
        var silent = new List<string>(); // ligados, mas sem dizer a bateria
        try
        {
            foreach (var c in RawGameController.RawGameControllers)
                // Controle com fio, ou receptor que se passa por um (GameSir Nova Lite), sempre diz 100%: não vale
                if (c.IsWireless && c.TryGetBatteryReport() is { FullChargeCapacityInMilliwattHours: > 0 and var full, RemainingCapacityInMilliwattHours: { } left } r)
                    list.Add(new("controle", c.DisplayName, (int)Math.Clamp(Math.Round(left * 100.0 / full), 0, 100), null,
                        r.Status == Windows.System.Power.BatteryStatus.Charging));
                else if (Gamepad.FromGameController(c) != null) silent.Add(c.DisplayName);
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
        if (silent.Count == 0) return list;
        for (var i = 0; i < 4 && silent.Count > 0; i++)
            if (XInputGetBatteryInformation(i, 0, out var b) == 0 && b.Type is 2 or 3 && b.Level <= 3)
            {
                list.Add(new("controle", silent[0], null, b.Level switch { 0 => "Vazia", 1 => "Baixa", 2 => "Média", _ => "Cheia" }, false));
                silent.RemoveAt(0);
            }
        return [.. list, .. silent.Select(n => new Battery("controle", n, null, null, false))];
    }

    [StructLayout(LayoutKind.Sequential)] struct XBattery { public byte Type, Level; }
    [DllImport("xinput1_4.dll")] static extern int XInputGetBatteryInformation(int user, byte device, out XBattery info);

    /// <summary>Pergunta ao G HUB, neste mesmo PC. Sem o G HUB aberto, a conexão é recusada.</summary>
    static async Task<List<Battery>> Logitech()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var ws = new ClientWebSocket();
        ws.Options.AddSubProtocol("json");
        ws.Options.SetRequestHeader("Origin", "file://");
        await ws.ConnectAsync(new Uri("ws://localhost:9010"), stop.Token);
        var found = new List<Battery>();
        foreach (var d in (await Get(ws, "/devices/list", stop.Token)).GetProperty("deviceInfos").EnumerateArray())
        {
            if (Str(d, "deviceType") != "HEADSET" || Str(d, "state") != "ACTIVE") continue;
            var b = await Get(ws, $"/battery/{Str(d, "id")}/state", stop.Token);
            if (b.TryGetProperty("percentage", out var p))
                found.Add(new("headset", Str(d, "displayName") ?? "Headset", (int)Math.Round(p.GetDouble()), null, b.TryGetProperty("charging", out var c) && c.GetBoolean()));
        }
        return found;
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;

    static async Task<JsonElement> Get(ClientWebSocket ws, string path, CancellationToken stop)
    {
        var ask = JsonSerializer.SerializeToUtf8Bytes(new { msgId = "", verb = "GET", path });
        await ws.SendAsync(ask, WebSocketMessageType.Text, true, stop);
        var buffer = new byte[16384];
        while (true)
        {
            using var text = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), stop);
                if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException("o G HUB fechou a conexão");
                text.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);
            var m = JsonDocument.Parse(Encoding.UTF8.GetString(text.ToArray())).RootElement;
            if (Str(m, "path") == path) return m.GetProperty("payload");
        }
    }
}
