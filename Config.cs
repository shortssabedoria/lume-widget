using System.Text.Json;

namespace LumeWidget;

public class WidgetConfig
{
    public string Type { get; set; } = "";
    public string? Color { get; set; }
    public string Drive { get; set; } = "C:";
    public Dictionary<string, bool> Flags { get; set; } = new();
    /// <summary>Atalhos da cápsula ou, em "jogos", os jogos adicionados à mão.</summary>
    public List<string> Shortcuts { get; set; } = new();
    /// <summary>Desligado no menu: continua na lista, mas não aparece na barra.</summary>
    public bool Off { get; set; }
    /// <summary>Jogos que a pessoa escondeu da bandeja.</summary>
    public List<string> Hidden { get; set; } = new();
    /// <summary>Quando cada jogo foi aberto por aqui (segundos Unix).</summary>
    public Dictionary<string, long> Played { get; set; } = new();
}

public class Config
{
    public string Theme { get; set; } = "azul";
    public double Opacity { get; set; } = 0.72;
    public double Scale { get; set; } = 1.0;
    public bool Topmost { get; set; }
    /// <summary>Ficar no espaço livre à esquerda da barra de tarefas.</summary>
    public bool Taskbar { get; set; }
    /// <summary>Procurar versão nova no GitHub.</summary>
    public bool Updates { get; set; } = true;
    /// <summary>Última versão já anunciada em uma notificação, para avisar uma vez só.</summary>
    public string? Announced { get; set; }
    public List<WidgetConfig> Widgets { get; set; } = new();
    /// <summary>Até que versão da lista padrão de widgets esta configuração já foi atualizada.</summary>
    public int Version { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // Fora de %APPDATA% para ser a mesma pasta seja qual for o programa que abriu a barra.
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lume-widget", "config.json");

    public static Config Load()
    {
        if (File.Exists(FilePath))
        {
            try
            {
                var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath));
                if (c != null)
                {
                    c.Opacity = Math.Clamp(c.Opacity, 0.2, 1);
                    c.Scale = Math.Clamp(c.Scale, 0.7, 2);
                    c.Widgets.RemoveAll(w => WidgetCatalog.Find(w.Type) == null);
                    if (c.Version < 1)
                    {
                        // O widget de bateria entra sozinho uma vez, antes da mídia; quem remover não o recebe de volta
                        var at = c.Widgets.FindIndex(w => w.Type is "midia" or "volume");
                        if (c.Widgets.All(w => w.Type != "bateria")) c.Widgets.Insert(at < 0 ? c.Widgets.Count : at, new WidgetConfig { Type = "bateria" });
                    }
                    if (c.Version < 2 && c.Widgets.All(w => w.Type != "jogos"))
                        c.Widgets.Insert(c.Widgets.FindIndex(w => w.Type == "atalhos") + 1, new WidgetConfig { Type = "jogos" });
                    c.Version = 2;
                    // O menu lista todos os tipos; os que a pessoa removeu antes aparecem desligados
                    foreach (var info in WidgetCatalog.All)
                        if (c.Widgets.All(w => w.Type != info.Type)) c.Widgets.Add(new WidgetConfig { Type = info.Type, Off = true });
                    return c;
                }
            }
            catch (JsonException)
            {
                File.Copy(FilePath, FilePath + ".invalido", true); // preserva o arquivo com problema
            }
        }
        return new Config
        {
            Version = 2,
            Widgets = new[] { "atalhos", "jogos", "cpu", "gpu", "ram", "disco", "rede", "bateria", "midia", "volume" }
                .Select(t => new WidgetConfig { Type = t }).ToList()
        };
    }

    [System.Text.Json.Serialization.JsonIgnore] public string Text => JsonSerializer.Serialize(this, Json);
    public Config Clone() => JsonSerializer.Deserialize<Config>(Text)!;
    public void CopyFrom(Config other)
    {
        var c = other.Clone();
        (Theme, Opacity, Scale, Topmost, Taskbar, Updates, Widgets, Version) = (c.Theme, c.Opacity, c.Scale, c.Topmost, c.Taskbar, c.Updates, c.Widgets, c.Version);
    }

    /// <summary>Nova ordem dos visíveis; os desligados ficam onde estão.</summary>
    public void SetOrder(List<WidgetConfig> visible)
    {
        for (int i = 0, k = 0; i < Widgets.Count; i++) if (!Widgets[i].Off) Widgets[i] = visible[k++];
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, Text);
        File.Move(tmp, FilePath, true);
    }
}
