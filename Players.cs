using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace LumeWidget;

public record Track(string App, string Title, string Artist, string Album, bool Playing, BitmapSource? Cover, BitmapSource? Icon);

/// <summary>
/// O que está tocando no Windows, em qualquer player que se registre nos controles de mídia
/// (Spotify, navegadores, VLC etc.). Usar só na thread da interface.
/// </summary>
public static class Players
{
    static readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    static readonly Dictionary<string, string> names = new();
    static GlobalSystemMediaTransportControlsSessionManager? manager;
    static List<Session> sessions = new();
    static HashSet<string> playing = new();
    static string? selected;
    static bool manual, started;
    static int version;

    public static event Action? Changed;
    /// <summary>Null = nenhum player aberto com algo para tocar.</summary>
    public static Track? Current { get; private set; }
    public static int Count => sessions.Count;

    public static async void Start()
    {
        if (started) return;
        started = true;
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            manager.SessionsChanged += (_, _) => ui.BeginInvoke(Reload);
            Reload();
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); started = false; }
    }

    static void Reload()
    {
        foreach (var s in sessions)
        {
            s.MediaPropertiesChanged -= OnMedia;
            s.PlaybackInfoChanged -= OnPlayback;
        }
        sessions = new();
        try
        {
            sessions = manager!.GetSessions().ToList();
            foreach (var s in sessions)
            {
                s.MediaPropertiesChanged += OnMedia;
                s.PlaybackInfoChanged += OnPlayback;
            }
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
        Refresh();
    }

    static void OnMedia(Session s, MediaPropertiesChangedEventArgs e) => ui.BeginInvoke(Refresh);
    static void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => ui.BeginInvoke(Refresh);

    static bool IsPlaying(Session s) => Is(s, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
    /// <summary>Trocando de faixa: não conta como pausa, para a barra não pular para outro player.</summary>
    static bool IsChanging(Session s) => Is(s, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing);

    static bool Is(Session s, GlobalSystemMediaTransportControlsSessionPlaybackStatus status)
    {
        try { return s.GetPlaybackInfo().PlaybackStatus == status; }
        catch (Exception) { return false; } // o player fechou agora; SessionsChanged vem em seguida
    }

    static Session? Selected => sessions.FirstOrDefault(s => s.SourceAppUserModelId == selected);

    /// <summary>
    /// Com mais de um tocando, vale o Spotify; sem ele, quem começou por último.
    /// A escolha feita com o clique fica até outro player começar a tocar.
    /// </summary>
    static void Choose()
    {
        var before = playing;
        playing = sessions.Where(s => IsPlaying(s) || (before.Contains(s.SourceAppUserModelId) && IsChanging(s))).Select(s => s.SourceAppUserModelId).ToHashSet();
        var justStarted = playing.FirstOrDefault(id => !before.Contains(id) && id != selected);
        var exists = Selected != null;
        if (justStarted != null || !exists) manual = false;
        if (manual) return;
        selected = playing.FirstOrDefault(id => id.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            ?? justStarted
            ?? (exists && playing.Contains(selected!) ? selected : playing.FirstOrDefault())
            ?? (exists ? selected : sessions.FirstOrDefault()?.SourceAppUserModelId);
    }

    static async void Refresh()
    {
        var mine = ++version;
        Choose();
        Track? track = null;
        try
        {
            if (Selected is { } s)
            {
                var p = await s.TryGetMediaPropertiesAsync();
                track = new Track(AppName(s.SourceAppUserModelId), string.IsNullOrEmpty(p.Title) ? "Sem título" : p.Title, p.Artist ?? "", p.AlbumTitle ?? "", IsPlaying(s), await Cover(p.Thumbnail), Icon(s.SourceAppUserModelId));
            }
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); } // o player fechou no meio da leitura
        if (mine != version) return; // já há uma leitura mais nova
        Current = track;
        Changed?.Invoke();
    }

    static async Task<BitmapSource?> Cover(Windows.Storage.Streams.IRandomAccessStreamReference? image)
    {
        if (image == null) return null;
        try
        {
            using var source = await image.OpenReadAsync();
            using var copy = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(copy);
            copy.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = 560;
            b.StreamSource = copy;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); return null; } // sem capa, o card mostra só o texto
    }

    /// <summary>Posição e duração do que está tocando, quando o player informa.</summary>
    public static (TimeSpan Position, TimeSpan Duration)? Timeline()
    {
        try
        {
            if (Selected is not { } s) return null;
            var t = s.GetTimelineProperties();
            var total = t.EndTime - t.StartTime;
            if (total <= TimeSpan.Zero) return null;
            var pos = t.Position - t.StartTime;
            if (IsPlaying(s)) pos += (DateTimeOffset.Now - t.LastUpdatedTime) * (s.GetPlaybackInfo().PlaybackRate ?? 1);
            return (pos < TimeSpan.Zero ? TimeSpan.Zero : pos > total ? total : pos, total);
        }
        catch (Exception) { return null; }
    }

    static readonly Dictionary<string, BitmapSource?> icons = new();
    static BitmapSource? Icon(string id) =>
        icons.TryGetValue(id, out var i) ? i : icons[id] = Native.ShellIcon(@"shell:AppsFolder\" + id, 128);

    static string AppName(string id) =>
        names.TryGetValue(id, out var n) ? n : names[id] = Shorten(Native.AppName(id) ?? "Mídia");

    /// <summary>"Navegador Opera GX" vira "Opera GX".</summary>
    static string Shorten(string name)
    {
        const string word = "Navegador ";
        return name.StartsWith(word, StringComparison.OrdinalIgnoreCase) && name.Length > word.Length ? name[word.Length..].Trim() : name;
    }

    /// <summary>Passa para o próximo player aberto.</summary>
    public static void Switch()
    {
        if (sessions.Count < 2) return;
        var i = sessions.FindIndex(s => s.SourceAppUserModelId == selected);
        (selected, manual) = (sessions[(i + 1) % sessions.Count].SourceAppUserModelId, true);
        Refresh();
    }

    public static void Previous() => Send(s => s.TrySkipPreviousAsync());
    public static void Toggle() => Send(s => s.TryTogglePlayPauseAsync());
    public static void Next() => Send(s => s.TrySkipNextAsync());

    static async void Send(Func<Session, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (Selected is { } s) await command(s); }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
    }
}
