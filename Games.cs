using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LumeWidget;

/// <summary>Um jogo da biblioteca. Photo = capa que preenche o quadro (e não um ícone).</summary>
public record Game(string Key, string Name, string? Source, string File, string? Args, long Played, BitmapSource? Image, bool Photo);

/// <summary>
/// Encontra os jogos instalados. Um atalho sozinho não prova nada (sobra depois de desinstalar),
/// então só entra o que ainda está no disco.
/// </summary>
public static class Games
{
    public static List<Game> Current { get; private set; } = new();
    /// <summary>A lista mudou. Chega na thread da janela.</summary>
    public static event Action? Changed;
    static bool scanning;
    static readonly Dictionary<string, BitmapSource?> images = new();

    /// <summary>Procura de novo, em segundo plano. Chame da thread da janela.</summary>
    public static void Refresh()
    {
        if (scanning) return;
        scanning = true;
        var ui = Application.Current.Dispatcher;
        var t = new Thread(() =>
        {
            var found = Scan();
            ui.BeginInvoke(() =>
            {
                scanning = false;
                if (found.SequenceEqual(Current)) return;
                Current = found;
                Changed?.Invoke();
            });
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); // os atalhos são lidos por COM
        t.Start();
    }

    /// <summary>Encontrados + adicionados à mão, os jogados há menos tempo primeiro. Sem os ocultos, a não ser que peça todos.</summary>
    public static List<Game> Library(WidgetConfig c, bool all = false)
    {
        var list = Current.ToList();
        foreach (var path in c.Shortcuts)
        {
            var g = new Game("atalho:" + path, CleanName(path), null, path, null, 0, Native.ShellIcon(path, 96), false);
            if (list.All(x => Plain(x.Name) != Plain(g.Name))) list.Add(g); // o mesmo jogo já encontrado
        }
        return list.Where(g => all || !c.Hidden.Contains(g.Key))
            .OrderByDescending(g => Math.Max(g.Played, c.Played.GetValueOrDefault(g.Key))).ThenBy(g => g.Name).ToList();
    }

    static string Plain(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    static string CleanName(string path) => Regex.Replace(Path.GetFileNameWithoutExtension(path), @"\s*-\s*(Atalho|Shortcut)( \(\d+\))?$", "", RegexOptions.IgnoreCase);

    static List<Game> Scan()
    {
        var found = new List<Game>();
        var known = new List<string>(); // pastas já resolvidas pelas lojas
        foreach (var source in new Action<List<Game>, List<string>>[] { Steam, Riot, Epic, Loose })
        {
            try { source(found, known); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trace.WriteLine(e); } // uma loja com arquivo estranho não derruba as outras
        }
        return found.DistinctBy(g => Plain(g.Name)).ToList();
    }

    static void Steam(List<Game> found, List<string> known)
    {
        var root = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (root == null) return;
        root = Path.GetFullPath(root);
        var index = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(index)) return;
        foreach (Match lib in Regex.Matches(File.ReadAllText(index), "\"path\"\\s+\"([^\"]+)\""))
        {
            var apps = Path.Combine(lib.Groups[1].Value.Replace(@"\\", @"\"), "steamapps");
            if (!Directory.Exists(apps)) continue;
            known.Add(apps);
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var text = File.ReadAllText(file);
                string Value(string key) => Regex.Match(text, $"\"{key}\"\\s+\"([^\"]*)\"").Groups[1].Value;
                var id = Value("appid");
                if (id is "" or "228980" || !int.TryParse(Value("StateFlags"), out var state) || (state & 4) == 0) continue; // 4 = instalado
                _ = long.TryParse(Value("LastPlayed"), out var played);
                var cover = SteamCover(Path.Combine(root, "appcache", "librarycache"), id);
                found.Add(new Game("steam:" + id, Value("name"), "Steam", "steam://rungameid/" + id, null, played,
                    Picture(cover ?? Path.Combine(root, "steam.exe")), cover != null));
            }
        }
    }

    static string? SteamCover(string cache, string id)
    {
        var dir = Path.Combine(cache, id);
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories)
            : Directory.Exists(cache) ? Directory.GetFiles(cache, id + "_*.jpg") : [];
        return new[] { "library_600x900.jpg", "library_capsule.jpg", "library_header.jpg", "header.jpg" }
            .Select(n => files.FirstOrDefault(f => f.EndsWith(n))).FirstOrDefault(f => f != null);
    }

    static void Riot(List<Game> found, List<string> known)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        var installs = Path.Combine(data, "RiotClientInstalls.json");
        if (!File.Exists(installs)) return;
        using var json = JsonDocument.Parse(File.ReadAllText(installs));
        if (!json.RootElement.TryGetProperty("rc_default", out var c) || c.GetString() is not { } client || !File.Exists(client)) return;
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(data, "Metadata"), "*.live"))
        {
            var id = Path.GetFileName(dir);
            var settings = Path.Combine(dir, id + ".product_settings.yaml");
            if (!File.Exists(settings)) continue;
            var text = File.ReadAllText(settings);
            string Value(string key) => Regex.Match(text, key + ":\\s*\"([^\"]*)\"").Groups[1].Value;
            var path = Value("product_install_full_path");
            if (path == "" || !Directory.Exists(path)) continue;
            known.Add(Path.GetFullPath(path));
            var product = id[..^5];
            var name = Path.GetFileNameWithoutExtension(Value("shortcut_name"));
            found.Add(new Game("riot:" + product, name != "" ? name : product, "Riot Games", Path.GetFullPath(client),
                $"--launch-product={product} --launch-patchline=live", 0, Picture(Path.Combine(dir, id + ".ico")), false));
        }
    }

    static void Epic(List<Game> found, List<string> known)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
#if TESTE
        dir = Path.Combine(Path.GetDirectoryName(Config.FilePath)!, "epic");
#endif
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            string Value(string key) => json.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var app = Value("AppName");
            var path = Value("InstallLocation");
            // Conteúdo extra (DLC) aponta para o jogo principal; programas não têm a categoria "games"
            if (path == "" || !Directory.Exists(path) || (Value("MainGameAppName") is var main && main != "" && main != app)
                || !json.RootElement.TryGetProperty("AppCategories", out var kinds) || kinds.EnumerateArray().All(k => k.GetString() != "games")) continue;
            path = Path.GetFullPath(path);
            known.Add(path);
            found.Add(new Game("epic:" + app, Value("DisplayName"), "Epic Games",
                $"com.epicgames.launcher://apps/{Value("CatalogNamespace")}%3A{Value("CatalogItemId")}%3A{app}?action=launch&silent=true", null, 0,
                Picture(Path.Combine(path, Value("LaunchExecutable"))), false));
        }
    }

    /// <summary>Jogos fora das lojas: os que o Windows já reconheceu como jogo e os atalhos para uma pasta "Games" ou "Jogos".</summary>
    static void Loose(List<Game> found, List<string> known)
    {
        var links = Links();
        var programs = links.Where(l => l.File.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(l.Target, @"\\(Games|Jogos)\\.+\.exe$", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(l.File + l.Target, "unins|desinst|setup|config", RegexOptions.IgnoreCase)).Select(l => l.Target).ToList();
        using (var store = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
            foreach (var id in store?.GetSubKeyNames() ?? [])
                using (var k = store!.OpenSubKey(id))
                    if (k?.GetValue("MatchedExeFullPath") is string exe) programs.Add(exe);

        foreach (var exe in programs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(exe) || known.Any(d => Inside(exe, d)) || Inside(exe, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) continue;
            // Abrir pelo atalho da pessoa, se houver: ele pode passar pelo launcher ou levar opções
            var link = links.FirstOrDefault(l => l.Target.Equals(exe, StringComparison.OrdinalIgnoreCase))
                ?? links.FirstOrDefault(l => l.File.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(l.Target) is { Length: > 3 } d && Inside(exe, d));
            var info = FileVersionInfo.GetVersionInfo(exe);
            var name = link != null ? CleanName(link.File) : new[] { info.ProductName, info.FileDescription }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim() ?? CleanName(exe);
            found.Add(new Game("exe:" + exe.ToLowerInvariant(), name, null, link?.File ?? exe, null, 0, Picture(exe), false));
        }
    }

    static bool Inside(string file, string dir) => dir != "" && file.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Target = programa do .lnk ou, em .url de loja, o arquivo do ícone (que fica na pasta do jogo).</summary>
    record Link(string File, string Target);

    static List<Link> Links()
    {
        var all = new List<Link>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var (folder, deep) in new[]
        {
            (Environment.SpecialFolder.DesktopDirectory, false), (Environment.SpecialFolder.CommonDesktopDirectory, false),
            (Environment.SpecialFolder.StartMenu, true), (Environment.SpecialFolder.CommonStartMenu, true)
        })
        {
            var dir = Environment.GetFolderPath(folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true }))
            {
                try
                {
                    if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) all.Add(new Link(file, (string)shell.CreateShortcut(file).TargetPath));
                    else if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = File.ReadAllText(file);
                        if (Regex.IsMatch(text, @"^URL=(?!https?:|file:)", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                            all.Add(new Link(file, Regex.Match(text, @"^IconFile=(.+?)\r?$", RegexOptions.Multiline).Groups[1].Value));
                    }
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            }
        }
        return all;
    }

    /// <summary>Capa (.jpg) ou ícone do arquivo. Guardada, para a lista não mudar a cada busca.</summary>
    static BitmapSource? Picture(string path)
    {
        if (images.TryGetValue(path, out var known)) return known;
        BitmapSource? image = null;
        if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                (b.CacheOption, b.DecodePixelWidth, b.UriSource) = (BitmapCacheOption.OnLoad, 180, new Uri(path));
                b.EndInit();
                b.Freeze();
                image = b;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { }
        }
        else image = Native.LoadIcon(path, 96);
        return images[path] = image;
    }
}

/// <summary>O "Modo de Jogo" das Configurações do Windows. Sem o valor gravado, o padrão do Windows é ligado.</summary>
static class GameMode
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\GameBar", Name = "AutoGameModeEnabled";
    public static bool On
    {
        get => Registry.GetValue(Key, Name, 1) is not 0;
        set => Registry.SetValue(Key, Name, value ? 1 : 0, RegistryValueKind.DWord);
    }
}
