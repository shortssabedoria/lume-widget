using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;

namespace LumeWidget;

/// <summary>Uma versão publicada no GitHub, com o endereço e a impressão digital do instalador.</summary>
public record Release(Version Version, string Page, string File, long Size, string Sha256);

/// <summary>
/// Procura versão nova nas releases do projeto e instala quando a pessoa pede.
/// A consulta não leva nenhum dado: é a mesma página pública que qualquer um abre no navegador.
/// </summary>
public static class Updates
{
    public enum Step { Idle, Checking, Latest, Found, Downloading, Installing, Failed }

    const string Asset = "Instalar-Lume-Widget.exe", Folder = "lume-atualizar-";
    static readonly string Api = "https://api.github.com/repos/shortssabedoria/lume-widget/releases/latest";
    static readonly string Files = "https://github.com/shortssabedoria/lume-widget/releases/download/";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static Version Current { get; } = Short(typeof(Updates).Assembly.GetName().Version!);
    public static Step State { get; private set; }
    /// <summary>A versão mais nova que a instalada, se já foi encontrada.</summary>
    public static Release? Found { get; private set; }
    /// <summary>De 0 a 100, durante o download.</summary>
    public static int Progress { get; private set; }
    public static string? Problem { get; private set; }
    /// <summary>Qualquer mudança acima. Chega na thread da janela.</summary>
    public static event Action? Changed;
    /// <summary>true: o instalador vai fechar o programa, grave tudo. false: ele desistiu e o programa continua.</summary>
    public static event Action<bool>? Leaving;

    static Updates()
    {
#if TESTE
        // Servidor de mentira, no próprio PC; sem ele, os testes não consultam nada
        Api = Environment.GetEnvironmentVariable("LUME_TESTE_API") ?? "";
        Files = Api[..(Api.LastIndexOf('/') + 1)];
#endif
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LumeWidget/" + Current);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
    static bool Busy => State is Step.Checking or Step.Downloading or Step.Installing;

    static void Set(Step step, string? problem = null) { (State, Problem) = (step, problem); Changed?.Invoke(); }

    /// <summary>Consulta logo depois de abrir e a cada 12 horas, enquanto a pessoa deixar.</summary>
    public static void Watch(Func<bool> allowed)
    {
        if (Api == "") return;
        CleanUp();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Files.StartsWith("https") ? 20 : 1) };
        timer.Tick += async (_, _) =>
        {
            timer.Interval = TimeSpan.FromHours(12);
            if (allowed()) await Check(false);
        };
        timer.Start();
    }

    /// <param name="asked">A pessoa pediu: mostra também "já é a mais nova" e as falhas. Sozinho, falha em silêncio.</param>
    public static async Task Check(bool asked)
    {
        if (Busy || Api == "") return;
        if (asked) Set(Step.Checking);
        try
        {
            using var json = JsonDocument.Parse(await http.GetStringAsync(Api));
            Found = Read(json.RootElement);
            Set(Found != null ? Step.Found : asked ? Step.Latest : Step.Idle);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Trace.WriteLine(e);
            if (Found != null) Set(Step.Found); // a novidade já encontrada continua valendo
            else if (asked) Set(Step.Failed, "Não consegui consultar as versões. Confira a internet e tente de novo.");
        }
    }

    /// <summary>Null = nada mais novo, ou a release ainda está sem o instalador.</summary>
    static Release? Read(JsonElement r)
    {
        if (!Version.TryParse(r.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) || Short(v) <= Current) return null;
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != Asset) continue;
            var file = a.GetProperty("browser_download_url").GetString() ?? "";
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (!file.StartsWith(Files) || !digest.StartsWith("sha256:")) return null; // só do nosso projeto e só o que dá para conferir
            return new Release(Short(v), r.GetProperty("html_url").GetString() ?? "", file, a.GetProperty("size").GetInt64(), digest[7..]);
        }
        return null;
    }

    /// <summary>Baixa, confere e abre o instalador, que fecha o programa, troca os arquivos e abre de novo.</summary>
    public static async Task Install()
    {
        if (Busy || Found is not { } r) return;
        Progress = 0;
        Set(Step.Downloading);
        string? folder = null;
        var left = false;
        try
        {
            folder = Directory.CreateTempSubdirectory(Folder).FullName;
            var path = Path.Combine(folder, Asset);
            await Download(r, path);

            // Aberto só para leitura até o fim: ninguém troca o arquivo entre a conferência e a execução
            using var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(hold));
            if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("O arquivo baixado não é igual ao publicado.");

            Set(Step.Installing);
            left = true;
            Leaving?.Invoke(true);
            using var setup = Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /REABRIR=1") { UseShellExecute = false })!;
            await setup.WaitForExitAsync();
            // Se deu certo, o instalador já fechou este programa e nada daqui para baixo acontece
            throw new InvalidDataException("A instalação não terminou.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Trace.WriteLine(e);
            if (left) Leaving?.Invoke(false);
            Set(Step.Failed, e is InvalidDataException ? e.Message + " Nada foi mudado." : "Não consegui baixar a atualização. Nada foi mudado.");
        }
        finally { Remove(folder); }
    }

    static async Task Download(Release r, string path)
    {
        using var stalled = new CancellationTokenSource();
        stalled.CancelAfter(TimeSpan.FromSeconds(30));
        using var reply = await http.GetAsync(r.File, HttpCompletionOption.ResponseHeadersRead, stalled.Token);
        reply.EnsureSuccessStatusCode();
        await using var from = await reply.Content.ReadAsStreamAsync(stalled.Token);
        await using var to = File.Create(path);
        var buffer = new byte[1 << 17];
        long done = 0;
        int n;
        while ((n = await from.ReadAsync(buffer, stalled.Token)) > 0)
        {
            stalled.CancelAfter(TimeSpan.FromSeconds(30)); // desiste só se parar de chegar
            if ((done += n) > r.Size) throw new InvalidDataException("O arquivo baixado não é igual ao publicado.");
            await to.WriteAsync(buffer.AsMemory(0, n), stalled.Token);
            var percent = (int)(done * 100 / r.Size);
            if (percent != Progress) { Progress = percent; Changed?.Invoke(); }
        }
    }

    static void Remove(string? folder)
    {
        try { if (folder != null) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
    }

    /// <summary>O instalador da última atualização não pôde apagar a si mesmo.</summary>
    static void CleanUp()
    {
        foreach (var old in Directory.GetDirectories(Path.GetTempPath(), Folder + "*"))
            if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddMinutes(-10)) Remove(old);
    }
}
