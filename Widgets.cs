using System.Diagnostics;
using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace LumeWidget;

public record Flag(string Key, string Label, bool Default);

/// <summary>Hint e Icon aparecem na lista de painéis do menu.</summary>
public record WidgetInfo(string Type, string Name, string Hint, string Icon, string Color, Flag[] Flags, Func<Widget> Create)
{
    public bool HasDrive;
}

/// <summary>Para criar um widget novo: escreva uma classe derivada de Widget e registre-a aqui.</summary>
public static class WidgetCatalog
{
    public static readonly WidgetInfo[] All =
    {
        new("atalhos", "Atalhos", "Programas a um clique", "\uE71B", "#B8C4D9", [], () => new ShortcutsWidget()),
        new("jogos", "Jogos", "Biblioteca de jogos", "\uE7FC", "#5AE0E8",
            [new("modo", "Mostrar o Modo de Jogo do Windows na bandeja", true)], () => new GamesWidget()),
        new("cpu", "CPU", "Uso do processador", "\uE950", "#4FA3FF", [], () => new CpuWidget()),
        new("gpu", "GPU", "Placa de vídeo e temperatura", "\uE7F4", "#6FE3A5",
            [new("temp", "Mostrar temperatura", true), new("vram", "Mostrar memória de vídeo", false)], () => new GpuWidget()),
        new("ram", "Memória", "Uso de RAM", "\uE964", "#F2D64B", [new("gb", "Mostrar GB em uso", true)], () => new RamWidget()),
        new("disco", "Disco", "Leitura, gravação e espaço", "\uEDA2", "#5AB4F5", [new("uso", "Mostrar espaço ocupado", false)], () => new DiskWidget()) { HasDrive = true },
        new("rede", "Rede", "Download e upload", "\uE701", "#4FA3FF", [new("bytes", "Usar MB/s em vez de Mb/s", false)], () => new NetworkWidget()),
        new("bateria", "Baterias", "Controle e headset, quando ligados", "\uE83F", "#7EE081",
            [new("controle", "Controle", true), new("headset", "Headset Logitech (precisa do G HUB aberto)", true)], () => new BatteryWidget()),
        new("midia", "Mídia", "O que está tocando", "\uE8D6", "#1ED760",
            [new("app", "Mostrar o player (ícone e, se couber, nome)", true), new("artista", "Mostrar o artista", true)], () => new MediaWidget()),
        new("volume", "Som", "Volume e saída de áudio", "\uE995", "#FFFFFF", [new("saida", "Mostrar o botão de trocar a saída", true)], () => new VolumeWidget()),
    };
    public static WidgetInfo? Find(string type) => All.FirstOrDefault(w => w.Type == type);
}

public abstract class Widget
{
    protected WidgetConfig Cfg = null!;
    protected WidgetInfo Info = null!;
    protected Brush Accent = Brushes.White;
    protected readonly StackPanel Row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    Theme theme = null!;
    /// <summary>0 = normal; de 1 a 3, cada nível encurta mais para caber na barra de tarefas.</summary>
    protected int Compact;
    /// <summary>Cards e janelas abrem para cima (barra na parte de baixo da tela).</summary>
    protected bool Above;

    public static Widget Create(WidgetConfig cfg, Theme theme, int compact, bool above)
    {
        var info = WidgetCatalog.Find(cfg.Type)!;
        var w = info.Create();
        (w.Cfg, w.Info, w.theme, w.Accent) = (cfg, info, theme, Ui.Brush(theme.AccentFor(cfg)));
        (w.Compact, w.Above) = (compact, above);
        w.Build();
        return w;
    }

    public FrameworkElement View => Row;
    protected abstract void Build();
    protected virtual void Update(Snapshot s) { }
    public void Tick(Snapshot s)
    {
        last = s;
        Update(s);
        RefreshCard();
    }
    /// <summary>Sobrou espaço na barra de tarefas: o widget pode crescer até este tanto. Devolve quanto usou.</summary>
    public virtual double Grow(double extra) => 0;
    /// <summary>Tamanhos decididos: o widget pode devolver o espaço que não está usando.</summary>
    public virtual void Settle() { }
    /// <summary>Nada para mostrar agora: a cápsula some até haver.</summary>
    public virtual bool Empty => false;
    /// <summary>Peça para a barra se remontar quando mudar o que o widget mostra (não só os valores).</summary>
    public Action? Refit;
    /// <summary>Chamado quando o widget sai da barra: solte aqui eventos e janelas.</summary>
    public virtual void Detach() { CloseCard(); CloseTray(); }
    /// <summary>Abre o menu, na página pedida.</summary>
    public Action<string>? OpenSettings;
    /// <summary>Grava a configuração sem remontar a barra.</summary>
    public Action? Save;

    // ---- Card que abre abaixo da cápsula ao passar o mouse ----
    Snapshot last = new();
    Popup? card;
    DispatcherTimer? wait;

    /// <summary>Conteúdo do card. Null = este widget não tem card agora.</summary>
    protected virtual FrameworkElement? Card(Snapshot s) => null;

    public void Attach(Pill pill)
    {
        wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        wait.Tick += (_, _) => { wait.Stop(); OpenCard(pill); };
        pill.MouseEnter += (_, _) => wait.Start();
        pill.MouseLeave += (_, _) => CloseCard();
    }

    void OpenCard(Pill pill)
    {
        if (card != null || TrayOpen || !pill.IsMouseOver || Card(last) is not { } content) return;
        card = new Popup
        {
            AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade,
            Child = Box(content, new Thickness(14, 12, 14, 14))
        };
        PlaceBy(card, pill);
        card.Child.IsHitTestVisible = false;
        card.IsOpen = true;
    }

    /// <summary>Centraliza a janela na cápsula, 6 px abaixo dela (ou acima, na barra de tarefas).</summary>
    protected void PlaceBy(Popup p, FrameworkElement pill)
    {
        p.PlacementTarget = pill;
        p.Placement = PlacementMode.Custom;
        // "size" vem sem a folga (Room) que o CardBox deixa em volta
        p.CustomPopupPlacementCallback = (size, target, _) =>
            [new CustomPopupPlacement(new Point((target.Width - size.Width) / 2 - CardBox.Room, Above ? -size.Height - CardBox.Room - 6 : target.Height - CardBox.Room + 6), PopupPrimaryAxis.Horizontal)];
    }

    protected void RefreshCard()
    {
        if (card == null) return;
        if (Card(last) is { } content) ((CardBox)card.Child).Content = content; else CloseCard();
    }

    protected void CloseCard()
    {
        wait?.Stop();
        if (card != null) card.IsOpen = false;
        card = null;
    }

    // ---- Bandeja: janela aberta por um clique na cápsula (jogos, volume) ----
    Popup? tray;
    protected bool TrayOpen => tray != null;
    protected UIElement TrayContent { set { if (tray != null) ((CardBox)tray.Child).Content = value; } }

    protected void OpenTray(UIElement content, Thickness padding)
    {
        CloseCard();
        CloseTray();
        var pill = (FrameworkElement)Row.Parent;
        var box = Box(content, padding);
        var mine = tray = new Popup { AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.Fade, Child = box };
        PlaceBy(mine, pill);
        // A barra não recebe foco, então o Windows não avisa sobre cliques fora: observa os botões do mouse e o Esc
        int[] keys = [0x01, 0x02, 0x1B];
        var held = new bool[3];
        bool Pressed(int i)
        {
            var state = Native.GetAsyncKeyState(keys[i]);
            var hit = !held[i] && (state & 0x8001) != 0;
            held[i] = (state & 0x8000) != 0;
            return hit;
        }
        for (var i = 0; i < 3; i++) Pressed(i);
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        watch.Tick += (_, _) =>
        {
            if (tray != mine) { watch.Stop(); return; }
            var click = Pressed(0) | Pressed(1);
            if (Pressed(2) || (click && !box.IsMouseOver && !pill.IsMouseOver)) CloseTray();
        };
        mine.IsOpen = true;
        watch.Start();
    }

    protected virtual void CloseTray()
    {
        if (tray != null) tray.IsOpen = false;
        tray = null;
    }

    protected CardBox Box(UIElement content, Thickness padding) => new(theme, theme.AccentFor(Cfg), content, padding);
    protected Brush TextColor => Ui.Brush(theme.Text);
    protected Brush TrackColor => Ui.Brush(theme.Track);
    protected bool Light => theme.Light;

    protected TextBlock CardText(string text, double size, bool strong) => new()
    {
        Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = new FontFamily("Segoe UI"),
        Foreground = Ui.Brush(strong ? theme.Text : theme.Dim), TextTrimming = TextTrimming.CharacterEllipsis
    };

    /// <summary>Card padrão: título e linhas de "nome: valor". Linhas sem valor não aparecem.</summary>
    protected FrameworkElement Details(string title, params (string Name, string? Value)[] rows)
    {
        var p = new StackPanel { Width = 250 };
        p.Children.Add(CardText(title, 14, true));
        foreach (var (name, value) in rows)
        {
            if (value == null) continue;
            var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var v = CardText(value, 12.5, true);
            v.Margin = new Thickness(12, 0, 0, 0);
            v.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(v, Dock.Right);
            line.Children.Add(v);
            line.Children.Add(CardText(name, 12.5, false));
            p.Children.Add(line);
        }
        return p;
    }

    protected static string? Opt(double? v, string format, string unit) => v == null ? null : Num(v, format, unit);
    protected static string? Size(double? v) => v >= 1L << 40 ? Num(v / (1L << 40), "0.00", " TB") : Opt(v / (1L << 30), v < 100L << 30 ? "0.0" : "0", " GB");

    protected bool On(string key) => Cfg.Flags.TryGetValue(key, out var v) ? v : Info.Flags.First(f => f.Key == key).Default;

    protected T Add<T>(T item) where T : FrameworkElement
    {
        item.ToolTip = null; // o card já explica; a dica cobriria o card
        Row.Children.Add(item);
        return item;
    }

    protected TextBlock Text(string text, Brush? color = null, bool dim = false) => Add(MakeText(text, color, dim));

    /// <summary>
    /// Número logo depois do rótulo. Reserva o espaço de um valor comum (<paramref name="sample"/>), para a barra não
    /// mudar de tamanho a cada leitura; a sobra, se houver, fica depois do número e não entre ele e o rótulo.
    /// </summary>
    protected TextBlock Number(string sample, bool dim = false)
    {
        var t = MakeNumber(sample, dim);
        Add((Grid)t.Parent);
        return t;
    }

    protected TextBlock MakeNumber(string sample, bool dim = false)
    {
        var t = MakeText("--", null, dim);
        var size = MakeText(sample, null, dim);
        size.Visibility = Visibility.Hidden;
        t.Margin = size.Margin = new Thickness(0, 0, 4, 0);
        var g = new Grid();
        g.Children.Add(size);
        g.Children.Add(t);
        return t;
    }

    /// <summary>Separa um número do anterior quando não há rótulo entre eles.</summary>
    protected static void Space(TextBlock number) => ((Grid)number.Parent).Margin = new Thickness(4, 0, 0, 0);

    protected TextBlock Glyph(string code, double size) => new()
    {
        Text = code, FontFamily = Ui.Symbols, FontSize = size, Foreground = Ui.Brush(theme.Text), Width = 20,
        TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    protected TextBlock MakeText(string text, Brush? color, bool dim) =>
        new()
        {
            Text = text, Foreground = color ?? Ui.Brush(dim ? theme.Dim : theme.Text),
            FontWeight = dim ? FontWeights.Normal : FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0)
        };

    protected Ring AddRing(string text)
    {
        var r = new Ring { Stroke = Accent, Track = Ui.Brush(theme.Track), Text = Ui.Brush(theme.Text), Label = text, Margin = new Thickness(0, 0, 6, 0) };
        Row.Children.Add(r);
        return r;
    }

    protected static string Num(double? v, string format, string unit) => (v is { } x ? x.ToString(format, Pt) : "--") + unit;
    protected static string Percent(double? v) => Num(v, "0", "%");
    protected static string Gb(double? v) => Num(v / (1L << 30), "0.0", " GB");
    /// <summary>Número curto, sem unidade, para a barra: 0,25 · 12,5 · 350 (rede), 0,2 · 12 · 350 (disco). O card mostra a unidade.</summary>
    protected static string Brief(double? v, string small, string medium) => Num(v, v >= 99.95 ? "0" : v >= 9.995 ? medium : small, "");
    protected static string Rate(double? v) => Num(v / (1 << 20), "0.0", " MB/s");
}

sealed class CpuWidget : Widget
{
    TextBlock use = null!;
    protected override void Build() { Text("CPU", Accent); use = Number("00%"); }
    protected override void Update(Snapshot s) => use.Text = Percent(s.Cpu);
    protected override FrameworkElement Card(Snapshot s)
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return Details(s.CpuName ?? "Processador", ("Uso", Percent(s.Cpu)), ("Velocidade", Opt(s.CpuGhz, "0.00", " GHz")),
            ("Processadores lógicos", Environment.ProcessorCount.ToString()),
            ("PC ligado há", up.Days > 0 ? $"{up.Days} d {up.Hours} h" : $"{up.Hours} h {up.Minutes} min"));
    }
}

sealed class GpuWidget : Widget
{
    TextBlock use = null!; TextBlock? temp, vram;
    protected override void Build()
    {
        Text("GPU", Accent);
        use = Number("00%");
        if (On("temp")) { temp = Number("00 °C"); Space(temp); }
        if (On("vram") && Compact < 1) { vram = Number("0,0 GB", dim: true); Space(vram); }
    }
    protected override void Update(Snapshot s)
    {
        use.Text = Percent(s.Gpu);
        if (temp != null) temp.Text = Num(s.GpuTemp, "0", " °C");
        if (vram != null) vram.Text = Gb(s.VramUsed);
    }
    protected override FrameworkElement Card(Snapshot s) => Details(s.GpuName ?? "Placa de vídeo NVIDIA não encontrada",
        ("Uso", Opt(s.Gpu, "0", "%")), ("Temperatura", Opt(s.GpuTemp, "0", " °C")),
        ("Memória de vídeo", s.VramTotal == null ? null : $"{Size(s.VramUsed)} de {Size(s.VramTotal)}"),
        ("Velocidade", Opt(s.GpuMhz, "0", " MHz")), ("Consumo", Opt(s.GpuWatts, "0", " W")), ("Ventoinha", Opt(s.GpuFan, "0", "%")));
}

sealed class RamWidget : Widget
{
    Ring ring = null!; TextBlock use = null!; TextBlock? gb;
    protected override void Build()
    {
        ring = AddRing("RAM");
        use = Number("00%");
        if (On("gb") && Compact < 1) { gb = Number("00,0 GB", dim: true); Space(gb); }
    }
    protected override void Update(Snapshot s)
    {
        ring.Value = s.Ram ?? 0;
        use.Text = Percent(s.Ram);
        if (gb != null) gb.Text = Gb(s.RamUsed);
    }
    protected override FrameworkElement Card(Snapshot s) => Details("Memória RAM", ("Uso", Percent(s.Ram)),
        ("Em uso", Size(s.RamUsed)), ("Disponível", Size(s.RamTotal - s.RamUsed)), ("Total", Size(s.RamTotal)));
}

sealed class DiskWidget : Widget
{
    Ring ring = null!; TextBlock? use, read, write;
    protected override void Build()
    {
        ring = AddRing(Cfg.Drive);
        if (On("uso") || Compact >= 2) use = Number("00%");
        if (Compact >= 2) return; // leitura e gravação ficam no card
        Text("L", Accent);
        read = Number("000");
        Text("G", Accent);
        write = Number("000");
    }
    protected override void Update(Snapshot s)
    {
        s.Disks.TryGetValue(Cfg.Drive, out var d);
        ring.Value = d?.Used ?? 0;
        if (use != null) use.Text = Percent(d?.Used);
        if (read != null) read.Text = Brief(d?.Read / (1 << 20), "0.0", "0");
        if (write != null) write.Text = Brief(d?.Write / (1 << 20), "0.0", "0");
    }
    protected override FrameworkElement Card(Snapshot s)
    {
        s.Disks.TryGetValue(Cfg.Drive, out var d);
        return Details(string.IsNullOrEmpty(d?.Label) ? $"Disco {Cfg.Drive}" : $"{d.Label} ({Cfg.Drive})", ("Ocupado", Opt(d?.Used, "0", "%")),
            ("Livre", Size(d?.Free)), ("Total", Size(d?.Total)), ("Leitura", Rate(d?.Read)), ("Gravação", Rate(d?.Write)));
    }
}

sealed class NetworkWidget : Widget
{
    TextBlock down = null!, up = null!;
    protected override void Build()
    {
        var wifi = Add(Glyph("\uE701", 14));
        wifi.Foreground = Accent;
        Text("↓", Accent);
        down = Number("0,00");
        Text("↑", Accent);
        up = Number("0,00");
    }
    string Short(double? v) => Brief(On("bytes") ? v / 1e6 : v * 8 / 1e6, "0.00", "0.0");
    string Format(double? v) => On("bytes") ? Num(v / 1e6, "0.00", " MB/s") : Num(v * 8 / 1e6, "0.00", " Mb/s");
    protected override void Update(Snapshot s) { down.Text = Short(s.Down); up.Text = Short(s.Up); }
    protected override FrameworkElement Card(Snapshot s) => s.Net is not { } n ? Details("Sem conexão") : Details(n.Name,
        ("Download", Format(s.Down)), ("Upload", Format(s.Up)), ("Velocidade do link", n.LinkSpeed >= 1e9 ? Num(n.LinkSpeed / 1e9, "0.#", " Gb/s") : Num(n.LinkSpeed / 1e6, "0", " Mb/s")),
        ("IP local", n.Ip), ("Total recebido", Size(n.Received)), ("Total enviado", Size(n.Sent)));
}

sealed class BatteryWidget : Widget
{
    readonly List<TextBlock?> levels = new();
    List<Battery> shown = new();

    List<Battery> Wanted => Batteries.Current.Where(b => On(b.Kind)).ToList();
    static string Shape(IEnumerable<Battery> all) => string.Join(",", all.Select(b => $"{b.Kind}{b.Percent != null}{b.Level}{b.Charging}"));
    static string Label(Battery b) => b.Percent is { } p ? Percent(p) : b.Level ?? "Ligado (não informa a bateria)";
    public override bool Empty => shown.Count == 0;

    protected override void Build()
    {
        shown = Wanted;
        foreach (var b in shown)
        {
            var icon = Add(Glyph(b.Kind == "headset" ? "\uE7F6" : "\uE7FC", 15));
            icon.Foreground = Accent;
            icon.Margin = new Thickness(levels.Count > 0 ? 4 : 0, 0, 3, 0);
            levels.Add(b.Percent == null && b.Level == null ? null : Number(b.Level ?? "00%"));
            if (b.Charging) Add(Glyph("\uE945", 11)).Width = 12;
        }
        Show();
        Batteries.Changed += OnChanged;
        Batteries.Start();
    }

    public override void Detach() { base.Detach(); Batteries.Changed -= OnChanged; }

    void OnChanged()
    {
        var now = Wanted;
        var same = Shape(now) == Shape(shown);
        shown = now;
        if (same) { Show(); RefreshCard(); } else Refit?.Invoke();
    }

    void Show()
    {
        for (var i = 0; i < levels.Count; i++)
        {
            if (levels[i] is not { } level) continue;
            level.Text = Label(shown[i]);
            var low = !shown[i].Charging && (shown[i].Percent <= 15 || shown[i].Level is "Vazia" or "Baixa");
            level.Foreground = low ? Ui.Brush(Light ? "#B45309" : "#FFC53D") : TextColor;
        }
    }

    protected override FrameworkElement? Card(Snapshot s) => Empty ? null : Details(shown.Count == 1 ? shown[0].Name : "Baterias",
        shown.Select(b => (b.Kind == "headset" ? "Headset" : "Controle", (string?)(Label(b) + (b.Charging ? " · carregando" : "")))).ToArray());
}

sealed class ShortcutsWidget : Widget
{
    protected override void Build()
    {
        foreach (var path in Cfg.Shortcuts)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            object content = Native.ShellIcon(path, 64) is { } img
                ? Ui.Sharp(new Image { Source = img, Width = Compact >= 3 ? 20 : 24, Height = Compact >= 3 ? 20 : 24 })
                : new TextBlock { Text = name[..Math.Min(2, name.Length)], Foreground = Accent, Width = 24, TextAlignment = TextAlignment.Center };
            var button = Ui.FlatButton(content, name, () => Ui.Open(path));
            button.Tag = path;
            Row.Children.Add(button);
        }
        if (Cfg.Shortcuts.Count == 0) Text("Arraste atalhos para cá", dim: true);
    }
}

/// <summary>Anel de progresso com texto no centro.</summary>
public sealed class Ring : FrameworkElement
{
    double value;
    public double Value { get => value; set { if (Math.Abs(this.value - value) < 0.5) return; this.value = value; InvalidateVisual(); } }
    public Brush Stroke = Brushes.White, Track = Brushes.Gray, Text = Brushes.White;
    public string Label = "";

    public Ring() { Width = Height = 26; VerticalAlignment = VerticalAlignment.Center; }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(13, 13);
        const double r = 11.5;
        dc.DrawEllipse(null, new Pen(Track, 2.4), c, r, r);
        var a = Math.Clamp(value, 0, 99.99) / 100 * 2 * Math.PI;
        if (a > 0.01)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(13, 13 - r), false, false);
                x.ArcTo(new Point(13 + r * Math.Sin(a), 13 - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(Stroke, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        var t = new FormattedText(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Label.Length > 2 ? 7.5 : 9.5, Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t, new Point(13 - t.Width / 2, 13 - t.Height / 2));
    }
}

public static class Ui
{
    /// <summary>Fonte de símbolos do Windows 11, com a do Windows 10 como reserva.</summary>
    public static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Redução de imagem com boa qualidade; a padrão do WPF serrilha.</summary>
    public static Image Sharp(Image i) { RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }

    /// <summary>Abre um programa, atalho ou endereço de loja.</summary>
    public static void Open(string path, string? args = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { Arguments = args ?? "", UseShellExecute = true, WorkingDirectory = File.Exists(path) ? Path.GetDirectoryName(path) : "" });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception { NativeErrorCode: not 1223 } or FileNotFoundException)
        {
            MessageBox.Show($"Não consegui abrir:\n{path}\n\n{e.Message}", "Lume Widget");
        }
        catch (System.ComponentModel.Win32Exception) { } // 1223: a pessoa cancelou o pedido de administrador
    }

    /// <summary>Barras de rolagem e controles deslizantes do Windows 11 dentro das bandejas.</summary>
    public static ResourceDictionary Fluent(bool light) =>
        new() { Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{(light ? "Light" : "Dark")}.xaml") };

    /// <summary>Capa quadrada de cantos redondos; ícones ficam inteiros sobre um fundo leve.</summary>
    public static FrameworkElement Cover(Game g, double size, Brush back)
    {
        var round = new CornerRadius(size / 5);
        var box = new Border { Width = size, Height = size, CornerRadius = round, Background = back };
        if (g.Image == null) box.Child = new TextBlock { Text = "\uE7FC", FontFamily = Symbols, FontSize = size / 2, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        else if (g.Photo)
        {
            box.Background = new ImageBrush(g.Image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.HighQuality);
        }
        else box.Child = Sharp(new Image { Source = g.Image, Margin = new Thickness(size / 14) });
        return box;
    }

    public static SolidColorBrush Brush(string hex)
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(hex); } catch (FormatException) { c = Colors.White; }
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Button FlatButton(object content, string tip, Action click)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetValue(Border.PaddingProperty, new Thickness(3));
        var inner = new FrameworkElementFactory(typeof(ContentPresenter));
        inner.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(inner);
        var b = new Button
        {
            Content = content, ToolTip = tip, Cursor = Cursors.Hand, Focusable = false, Background = Brushes.Transparent,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = border }
        };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.MouseEnter += (_, _) => b.Background = Brush("#30FFFFFF");
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.Click += (_, _) => click();
        return b;
    }
}
