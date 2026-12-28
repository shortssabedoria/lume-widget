using Microsoft.Win32;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace LumeWidget;

/// <summary>
/// O menu é a própria barra: as cápsulas de verdade num palco com o papel de parede da pessoa. Escolher uma
/// ilumina a janela com a cor dela. Tudo vale e é gravado na hora; "Desfazer" volta um passo de cada vez.
/// </summary>
public sealed class SettingsWindow : Window
{
    static readonly string[] Palette = { "#4FA3FF", "#5AE0E8", "#6FE3A5", "#F2D64B", "#FF9A4D", "#FF6B7A", "#C58BFF", "#B8C4D9" };
    static readonly Brush Night = Ui.Brush("#0E0E12"), Surface = Ui.Brush("#17171D"), Raised = Ui.Brush("#23232B"), Edge = Ui.Brush("#32323C"),
        Ink = Ui.Brush("#F4F3F7"), Soft = Ui.Brush("#A6A4B0"), Unlit = Ui.Brush("#52505E");
    static readonly (string Id, string Name)[] Pages = { ("paineis", "Barra"), ("tema", "Tema"), ("lugar", "Lugar"), ("jogos", "Jogos"), ("atalhos", "Atalhos") };
    static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    static string page = "paineis";

    readonly Config cfg;
    readonly Action show, save;
    readonly Stack<Config> history = new();
    Config last;
    string? lastStep;
    DateTime lastTime;
    Snapshot snapshot;
    WidgetConfig? chosen;

    readonly Border glow = new() { Height = 420, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    readonly StackPanel nav = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel body = new() { Margin = new Thickness(32, 4, 32, 16) };
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly Button undo;
    readonly StackPanel news = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly List<Widget> living = new();

    /// <param name="show">Remonta a barra com a configuração atual.</param>
    /// <param name="save">Grava a configuração.</param>
    public SettingsWindow(Config cfg, Snapshot now, Action show, Action save)
    {
        (this.cfg, this.show, this.save, snapshot, last) = (cfg, show, save, now, cfg.Clone());
        Title = "Lume Widget";
        Width = 1000; Height = Math.Min(720, SystemParameters.WorkArea.Height); MinWidth = 860; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ThemeMode = ThemeMode.Dark;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Background = Night;
        Foreground = Ink;
        UseLayoutRounding = true;

        var head = new Grid { Margin = new Thickness(32, 16, 32, 20) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        brand.Children.Add(Ui.Sharp(new Image { Source = BitmapFrame.Create(new Uri("pack://application:,,,/lume.ico")), Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0) }));
        brand.Children.Add(Label("lume", 22, Ink, true, Display));
        head.Children.Add(brand);
        head.Children.Add(new Border
        {
            Child = nav, Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22),
            Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Center
        });
        undo = Capsule("Desfazer", "Desfazer a última mudança (Ctrl+Z)", Undo, "\uE7A7");
        undo.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(undo);

        var foot = new DockPanel { Margin = new Thickness(32, 8, 32, 14) };
        var version = new StackPanel { Orientation = Orientation.Horizontal };
        version.Children.Add(Label($"Versão {Updates.Current}", 12, Soft));
        var look = Capsule(null, "Procurar atualização", () => _ = Updates.Check(true), "\uE72C");
        (look.Margin, look.Padding) = (new Thickness(10, 0, 0, 0), new Thickness(9));
        version.Children.Add(look);
        foot.Children.Add(Right(version));
        foot.Children.Add(news);
        ShowUpdate();

        scroll.Content = body;
        var column = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        column.Children.Add(head);
        column.Children.Add(foot);
        column.Children.Add(scroll);
        var root = new Grid();
        root.Children.Add(glow);
        root.Children.Add(column);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            // Barra de título da mesma cor da janela (Windows 11; no 10 a chamada não faz nada)
            var color = 0x120E0E; // 0xBBGGRR
            _ = Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 35, ref color, 4);
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { Undo(); e.Handled = true; } };
        Games.Changed += Draw;
        Closed += (_, _) => { Games.Changed -= Draw; Clear(); };
        Games.Refresh();
        Draw();
    }

    // ---- Mudanças ----
    /// <summary>Vale na barra e grava. step: mudanças seguidas do mesmo controle (arrastar um deslizante) contam como um passo só.</summary>
    void Changed(bool redraw = true, string? step = null)
    {
        if (cfg.Text == last.Text) return;
        if (step == null || step != lastStep || DateTime.Now - lastTime > TimeSpan.FromSeconds(1.5)) history.Push(last);
        (last, lastStep, lastTime) = (cfg.Clone(), step, DateTime.Now);
        show();
        save();
        if (redraw) Draw(); else undo.IsEnabled = true;
    }

    void Undo()
    {
        if (!history.TryPop(out var before)) return;
        var at = chosen == null ? -1 : cfg.Widgets.IndexOf(chosen);
        cfg.CopyFrom(before);
        chosen = cfg.Widgets.ElementAtOrDefault(at);
        (last, lastStep) = (cfg.Clone(), null);
        show();
        save();
        Draw();
    }

    /// <summary>A própria barra mudou e gravou a configuração (arrastar, soltar atalho, abrir jogo).</summary>
    public void Reload()
    {
        if (cfg.Text != last.Text) history.Push(last);
        (last, lastStep) = (cfg.Clone(), null);
        Draw();
    }

    public void Tick(Snapshot s)
    {
        snapshot = s;
        foreach (var w in living) w.Tick(s);
    }

    /// <summary>Rodapé: o andamento da atualização ou, sem novidade, o lembrete de que tudo já fica salvo.</summary>
    public void ShowUpdate()
    {
        news.Children.Clear();
        void Say(string text, bool strong = false)
        {
            var t = Label(text, strong ? 13 : 12, strong ? Ink : Soft, strong);
            (t.VerticalAlignment, t.Margin) = (VerticalAlignment.Center, new Thickness(0, 0, 12, 0));
            news.Children.Add(t);
        }
        void Offer(string text, Action click, bool main = false)
        {
            var b = Capsule(text, text, click);
            b.Margin = new Thickness(0, 0, 8, 0);
            if (main) (b.Background, b.BorderBrush, ((TextBlock)((StackPanel)b.Content).Children[0]).Foreground) = (Ui.Brush("#6FE3A5"), Brushes.Transparent, Night);
            news.Children.Add(b);
        }
        void Page() { if (Updates.Found is { } r) Ui.Open(r.Page); }
        switch (Updates.State)
        {
            case Updates.Step.Checking: Say("Procurando versão nova…"); break;
            case Updates.Step.Latest: Say("Você já tem a versão mais nova."); break;
            case Updates.Step.Found:
                Say($"A versão {Updates.Found!.Version} está disponível", true);
                Offer("Atualizar agora", () => _ = Updates.Install(), true);
                Offer("O que mudou", Page);
                break;
            case Updates.Step.Downloading: Say($"Baixando a versão {Updates.Found!.Version}… {Updates.Progress}%", true); break;
            case Updates.Step.Installing: Say("Instalando. O Lume fecha e abre sozinho em seguida.", true); break;
            case Updates.Step.Failed:
                Say(Updates.Problem!, true);
                if (Updates.Found == null) Offer("Tentar de novo", () => _ = Updates.Check(true));
                else
                {
                    Offer("Tentar de novo", () => _ = Updates.Install());
                    Offer("Baixar pela página", Page);
                }
                break;
            default: Say("Tudo o que você muda vale na hora e já fica salvo."); break;
        }
    }

    public void Go(string id) { page = id; scroll.ScrollToTop(); Draw(); }

    WidgetConfig Of(string type) => cfg.Widgets.First(w => w.Type == type);
    Theme Look => Theme.Get(cfg.Theme);

    // ---- Desenho ----
    void Clear() { foreach (var w in living) w.Detach(); living.Clear(); }

    void Draw()
    {
        if (chosen == null || !cfg.Widgets.Contains(chosen)) chosen = cfg.Widgets.FirstOrDefault(w => !w.Off) ?? cfg.Widgets[0];
        undo.IsEnabled = history.Count > 0;

        // A luz da janela: a cor da cápsula escolhida ou, nas outras páginas, a da marca
        var light = page switch { "paineis" => Bright(Look.AccentFor(chosen)), "jogos" => Bright(Look.AccentFor(Of("jogos"))), _ => Ui.Brush("#7FA8FF") };
        Resources["Luz"] = light;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            foreach (var key in new[] { "SliderTrackValueFill", "SliderThumbBackground" }) Resources[key + state] = light;
        var c = light.Color;
        glow.Background = new RadialGradientBrush(Color.FromArgb(70, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)) { Center = new Point(0.5, 0), GradientOrigin = new Point(0.5, 0), RadiusX = 0.62, RadiusY = 1 };

        nav.Children.Clear();
        foreach (var (id, name) in Pages)
        {
            var on = id == page;
            var b = Bare(Label(name, 14, on ? Night : Ink, on), name, () => Go(id));
            (b.Background, b.Padding) = (on ? light : Brushes.Transparent, new Thickness(18, 6, 18, 8));
            nav.Children.Add(b);
        }

        Clear();
        body.Children.Clear();
        switch (page)
        {
            case "tema": Stage(false); Themes(); break;
            case "lugar": Place(); break;
            case "jogos": GameShelf(); break;
            case "atalhos": Shortcuts(); break;
            default: Stage(true); Shelf(); Inspector(); break;
        }
    }

    /// <summary>Cores feitas para fundo claro (tema Claro) sumiriam nesta janela: clareia até dar para ver.</summary>
    static SolidColorBrush Bright(string hex)
    {
        var c = Ui.Brush(hex).Color;
        while (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B < 135) c = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.12 + 1), (byte)(c.G + (255 - c.G) * 0.12 + 1), (byte)(c.B + (255 - c.B) * 0.12));
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    void Heading(string title, string hint)
    {
        body.Children.Add(Label(title, 26, Ink, true, Display));
        var h = Label(hint, 14, Soft);
        (h.TextWrapping, h.Margin) = (TextWrapping.Wrap, new Thickness(0, 2, 0, 18));
        body.Children.Add(h);
    }

    // ---- Barra: palco, apagadas e ajustes da escolhida ----
    void Stage(bool editable)
    {
        var bar = new CenteredWrap { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 22, 18, 22), Background = Brushes.Transparent };
        foreach (var w in cfg.Widgets.Where(w => !w.Off))
        {
            var widget = Widget.Create(w, Look, 0, false);
            widget.Tick(snapshot);
            widget.Settle();
            living.Add(widget);
            FrameworkElement view = widget.View;
            if (widget.Empty) view = Badge(w, Ui.Brush(Look.Text), Ui.Brush(Look.AccentFor(w))); // nada ligado agora: mostra o nome
            var pill = Look.Pill(view, cfg.Opacity, Look.AccentFor(w));
            pill.IsHitTestVisible = false;
            pill.Margin = new Thickness(3);
            // Anel de luz em volta da escolhida
            var ring = new Border { Child = pill, CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Tag = w };
            if (editable && w == chosen) ring.BorderBrush = (Brush)Resources["Luz"];
            var b = Bare(ring, WidgetCatalog.Find(w.Type)!.Name, () => { chosen = w; Draw(); });
            (b.Padding, b.Margin, b.Tag, b.IsHitTestVisible) = (new Thickness(0), new Thickness(1, 3, 1, 3), w, editable);
            b.Focusable = editable;
            bar.Children.Add(b);
        }
        if (bar.Children.Count == 0) bar.Children.Add(new Border { Background = Ui.Brush("#D90E0E12"), CornerRadius = new CornerRadius(19), Padding = new Thickness(18, 8, 18, 10), Child = Label("Sua barra está apagada. Acenda uma cápsula aqui embaixo.", 14, Ink) });
        if (editable) Draggable(bar);
        body.Children.Add(Scene(bar, 26, editable ? 176 : 132, Edge, 1));
        var hint = Label(editable ? "Clique em uma cápsula para ajustar. Arraste para trocar de lugar." : "É assim que a sua barra fica.", 13, Soft);
        (hint.HorizontalAlignment, hint.Margin) = (HorizontalAlignment.Center, new Thickness(0, 9, 0, 14));
        body.Children.Add(hint);
    }

    void Draggable(Panel bar)
    {
        FrameworkElement? held = null;
        var start = new Point();
        var moving = false;
        bar.PreviewMouseLeftButtonDown += (_, e) => { held = bar.Children.OfType<Button>().FirstOrDefault(b => b.IsMouseOver); start = e.GetPosition(bar); moving = false; };
        bar.PreviewMouseMove += (_, e) =>
        {
            if (held == null || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(bar);
            if (!moving)
            {
                if ((p - start).Length < 8) return;
                moving = true;
                bar.CaptureMouse(); // o botão perde o clique
                held.Opacity = 0.55;
            }
            // Antes dela: as de linhas acima e, na mesma linha, as que têm o centro à esquerda do mouse
            var to = bar.Children.OfType<FrameworkElement>().Count(b =>
            {
                if (b == held) return false;
                var r = b.TransformToAncestor(bar).TransformBounds(new Rect(b.RenderSize));
                return r.Bottom < p.Y || (r.Top <= p.Y && r.Left + r.Width / 2 < p.X);
            });
            if (to == bar.Children.IndexOf(held)) return;
            bar.Children.Remove(held);
            bar.Children.Insert(to, held);
            bar.UpdateLayout();
        };
        void Drop()
        {
            if (!moving || held == null) { held = null; return; }
            (var item, held, moving) = (held, null, false);
            bar.ReleaseMouseCapture();
            chosen = (WidgetConfig)item.Tag;
            cfg.SetOrder(bar.Children.OfType<Button>().Select(b => (WidgetConfig)b.Tag).ToList());
            if (cfg.Text == last.Text) Draw(); else Changed();
        }
        bar.PreviewMouseLeftButtonUp += (_, e) => { if (moving) e.Handled = true; Drop(); };
        bar.LostMouseCapture += (_, e) => { if (e.OriginalSource == bar) Drop(); };
    }

    /// <summary>Ícone e nome do widget, para quando não há a cápsula viva.</summary>
    static StackPanel Badge(WidgetConfig w, Brush text, Brush icon)
    {
        var info = WidgetCatalog.Find(w.Type)!;
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Symbol(info.Icon, 15, icon));
        var t = Label(NameOf(w, info), 13.5, text);
        t.Margin = new Thickness(7, 0, 4, 1);
        p.Children.Add(t);
        return p;
    }

    static string NameOf(WidgetConfig w, WidgetInfo info) => info.HasDrive ? "Disco " + w.Drive : info.Name;

    void Shelf()
    {
        var off = cfg.Widgets.Where(w => w.Off).ToList();
        var drive = Drives().FirstOrDefault(d => cfg.Widgets.All(w => w.Type != "disco" || w.Drive != d));
        if (off.Count == 0 && drive == null) return;
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
        void Ghost(UIElement content, string name, Action click)
        {
            var g = new Grid { Height = 36 };
            g.Children.Add(new Rectangle { RadiusX = 18, RadiusY = 18, Stroke = Unlit, StrokeThickness = 1, StrokeDashArray = [4, 3] });
            g.Children.Add(new Border { Child = content, Padding = new Thickness(12, 0, 12, 0) });
            var b = Bare(g, name, click);
            (b.Padding, b.Margin) = (new Thickness(0), new Thickness(4));
            row.Children.Add(b);
        }
        if (off.Count > 0)
        {
            var t = Label("Apagadas", 13, Soft, true);
            t.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(t);
        }
        foreach (var w in off) Ghost(Badge(w, Soft, Unlit), "Acender " + NameOf(w, WidgetCatalog.Find(w.Type)!), () => { w.Off = false; chosen = w; Changed(); });
        if (drive != null)
            Ghost(Label("+  Disco " + drive, 13.5, Soft), "Adicionar o disco " + drive, () =>
            {
                chosen = new WidgetConfig { Type = "disco", Drive = drive };
                cfg.Widgets.Insert(cfg.Widgets.FindLastIndex(w => w.Type == "disco") + 1, chosen);
                Changed();
            });
        body.Children.Add(row);
    }

    static List<string> Drives() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name.TrimEnd('\\')).ToList();

    void Inspector()
    {
        var (w, info) = (chosen!, WidgetCatalog.Find(chosen!.Type)!);
        var light = (SolidColorBrush)Resources["Luz"];

        // O anel do ícone do programa, aceso na cor da cápsula
        var ring = new Grid { Width = 84, Height = 84, Margin = new Thickness(4, 0, 26, 0), VerticalAlignment = VerticalAlignment.Top };
        ring.Children.Add(new Ellipse { Stroke = w.Off ? Unlit : light, StrokeThickness = 4, Margin = new Thickness(6), Effect = w.Off ? null : new DropShadowEffect { Color = light.Color, BlurRadius = 18, ShadowDepth = 0 } });
        var icon = Symbol(info.Icon, 30, w.Off ? Soft : Ink);
        (icon.Width, icon.HorizontalAlignment) = (40, HorizontalAlignment.Center);
        ring.Children.Add(icon);

        var right = new StackPanel();
        var top = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        if (!w.Off)
        {
            var lit = cfg.Widgets.Where(x => !x.Off).ToList();
            var i = lit.IndexOf(w);
            void Move(int delta) { (lit[i], lit[i + delta]) = (lit[i + delta], lit[i]); cfg.SetOrder(lit); Changed(); }
            var back = Capsule(null, "Mover para a esquerda", () => Move(-1), "\uE76B");
            back.IsEnabled = i > 0;
            var next = Capsule(null, "Mover para a direita", () => Move(1), "\uE76C");
            next.IsEnabled = i < lit.Count - 1;
            actions.Children.Add(back);
            actions.Children.Add(next);
        }
        if (cfg.Widgets.Count(x => x.Type == w.Type) > 1) actions.Children.Add(Capsule("Remover", "Remover " + NameOf(w, info), () => { cfg.Widgets.Remove(w); Changed(); }));
        actions.Children.Add(Capsule(w.Off ? "Acender" : "Apagar", (w.Off ? "Acender " : "Apagar ") + NameOf(w, info), () => { w.Off = !w.Off; Changed(); }));
        foreach (Button b in actions.Children) b.Margin = new Thickness(6, 0, 0, 0);
        top.Children.Add(Right(actions));
        var names = new StackPanel();
        names.Children.Add(Label(NameOf(w, info), 24, Ink, true, Display));
        names.Children.Add(Label(info.Hint, 14, Soft));
        top.Children.Add(names);
        right.Children.Add(top);

        var row = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (w.Type is "atalhos" or "jogos") row.Children.Add(Spaced(Capsule(w.Type == "jogos" ? "Escolher os jogos" : "Escolher os atalhos", "Abrir a página " + info.Name, () => Go(w.Type))));
        if (info.HasDrive)
            foreach (var d in Drives())
                row.Children.Add(Spaced(Lamp("Disco " + d, "Mostrar o disco " + d, w.Drive == d, _ => { w.Drive = d; if (cfg.Text == last.Text) Draw(); else Changed(); })));
        foreach (var f in info.Flags)
            row.Children.Add(Spaced(Lamp(f.Label, f.Label, w.Flags.TryGetValue(f.Key, out var v) ? v : f.Default, on => { w.Flags[f.Key] = on; Changed(); })));
        if (row.Children.Count > 0) right.Children.Add(row);

        if (w.Type != "atalhos") // os atalhos usam os ícones dos programas
        {
            var colors = new WrapPanel { Margin = new Thickness(-4, 8, 0, 0) };
            var auto = Capsule("Cor do tema", "Usar a cor do tema", () => { w.Color = null; Changed(); });
            (auto.Margin, auto.BorderBrush) = (new Thickness(4, 0, 8, 0), w.Color == null ? light : Edge);
            colors.Children.Add(auto);
            foreach (var hex in Palette)
            {
                // Pequenos anéis de luz; o escolhido fica cheio
                var on = w.Color == hex;
                var dot = new Ellipse { Width = 22, Height = 22, Stroke = Ui.Brush(hex), StrokeThickness = 4, Fill = on ? Ui.Brush(hex) : Brushes.Transparent };
                if (on) dot.Effect = new DropShadowEffect { Color = Ui.Brush(hex).Color, BlurRadius = 12, ShadowDepth = 0 };
                var b = Bare(dot, "Cor " + hex, () => { w.Color = hex; Changed(); });
                b.Padding = new Thickness(6);
                colors.Children.Add(b);
            }
            right.Children.Add(colors);
        }

        var line = new DockPanel();
        line.Children.Add(ring);
        line.Children.Add(right);
        body.Children.Add(new Border { Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26), Padding = new Thickness(22, 20, 22, 20), Child = line });
    }

    // ---- Tema ----
    void Themes()
    {
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 0, -6, 12) };
        foreach (var t in Theme.All)
        {
            var on = t == Look;
            var sample = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sample.Children.Add(Label("CPU", 13, Ui.Brush(t.Accent ?? "#4FA3FF"), true));
            var n = Label("24%", 13, Ui.Brush(t.Text), true);
            n.Margin = new Thickness(6, 0, 0, 0);
            sample.Children.Add(n);
            var pill = t.Pill(sample, t.Opacity, t.Accent ?? "#4FA3FF");
            (pill.HorizontalAlignment, pill.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            var p = new StackPanel();
            p.Children.Add(Scene(pill, 18, 78, on ? (Brush)Resources["Luz"] : Edge, 2));
            var name = Label(t.Name, 13.5, on ? Ink : Soft, on);
            (name.HorizontalAlignment, name.Margin) = (HorizontalAlignment.Center, new Thickness(0, 5, 0, 0));
            p.Children.Add(name);
            // Cada tema começa na opacidade que combina com ele
            var b = Bare(p, "Tema " + t.Name, () => { (cfg.Theme, cfg.Opacity) = (t.Id, t.Opacity); Changed(); });
            (b.Padding, b.HorizontalContentAlignment, b.HorizontalAlignment) = (new Thickness(6, 4, 6, 4), HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
            grid.Children.Add(b);
        }
        body.Children.Add(grid);
        body.Children.Add(SliderRow("Opacidade", 0.2, 1, cfg.Opacity, v => cfg.Opacity = v));
        body.Children.Add(SliderRow("Tamanho", 0.7, 2, cfg.Scale, v => cfg.Scale = v));
        if (cfg.Taskbar) body.Children.Add(Label("Na barra de tarefas, o tamanho vai só até a altura dela.", 12.5, Soft));
    }

    DockPanel SliderRow(string text, double min, double max, double value, Action<double> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var number = Label(value.ToString("P0"), 14, Ink);
        (number.Width, number.TextAlignment) = (56, TextAlignment.Right);
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 0.05, IsSnapToTickEnabled = true, SmallChange = 0.05, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(s, text);
        s.ValueChanged += (_, _) =>
        {
            set(Math.Round(s.Value, 2));
            number.Text = s.Value.ToString("P0");
            Changed(false, text); // sem redesenhar: a pessoa ainda está segurando o controle
            foreach (var pill in OnStage()) pill.Fade(cfg.Opacity);
        };
        row.Children.Add(Right(number));
        var label = Label(text, 14, Ink);
        label.Width = 96;
        row.Children.Add(label);
        row.Children.Add(s);
        return row;
    }

    /// <summary>As cápsulas que estão no palco agora.</summary>
    IEnumerable<Pill> OnStage() => living.Select(w => w.View.Parent).OfType<Pill>();

    // ---- Lugar ----
    void Place()
    {
        Heading("Onde ela mora", "Escolha o canto da tela em que a barra fica.");
        var row = new UniformGrid { Columns = 2, Margin = new Thickness(-8, 0, -8, 18) };
        foreach (var (taskbar, name, hint) in new[] { (true, "Na barra de tarefas", "À esquerda. As cápsulas encurtam até caber."), (false, "No topo da tela", "No centro, soltas sobre a área de trabalho.") })
        {
            var on = cfg.Taskbar == taskbar;
            var light = (Brush)Resources["Luz"];
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = taskbar ? new Thickness(8, 0, 0, 5) : new Thickness(0, 9, 0, 0), HorizontalAlignment = taskbar ? HorizontalAlignment.Left : HorizontalAlignment.Center, VerticalAlignment = taskbar ? VerticalAlignment.Bottom : VerticalAlignment.Top };
            foreach (var width in new[] { 26, 34, 22, 40 })
                pills.Children.Add(new Border { Width = width, Height = 10, CornerRadius = new CornerRadius(5), Background = on ? light : Soft, Margin = new Thickness(0, 0, 4, 0) });
            var screen = new Grid();
            screen.Children.Add(new Border { Height = 20, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.Brush("#D916161C"), CornerRadius = new CornerRadius(0, 0, 16, 16) });
            screen.Children.Add(pills);
            var p = new StackPanel();
            p.Children.Add(new Border { Height = 190, CornerRadius = new CornerRadius(18), Background = Wallpaper(), BorderBrush = on ? light : Edge, BorderThickness = new Thickness(2), Child = screen });
            var title = Label(name, 16, on ? Ink : Soft, true);
            title.Margin = new Thickness(4, 10, 0, 0);
            p.Children.Add(title);
            var h = Label(hint, 13, Soft);
            h.Margin = new Thickness(4, 1, 0, 0);
            p.Children.Add(h);
            var b = Bare(p, name, () => { cfg.Taskbar = taskbar; Changed(); });
            (b.Padding, b.HorizontalContentAlignment, b.HorizontalAlignment) = (new Thickness(8), HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
            row.Children.Add(b);
        }
        body.Children.Add(row);
        var lamps = new WrapPanel();
        lamps.Children.Add(Spaced(Lamp("Abrir junto com o Windows", "Abrir junto com o Windows", Autostart.Enabled, v => Autostart.Enabled = v)));
        if (!cfg.Taskbar) // na barra de tarefas já fica sempre visível
            lamps.Children.Add(Spaced(Lamp("Ficar por cima das janelas (menos em tela cheia)", "Ficar por cima das janelas", cfg.Topmost, v => { cfg.Topmost = v; Changed(false); })));
        lamps.Children.Add(Spaced(Lamp("Avisar quando sair versão nova", "Avisar quando sair versão nova", cfg.Updates, v => { cfg.Updates = v; Changed(false); })));
        body.Children.Add(lamps);
    }

    // ---- Jogos ----
    void GameShelf()
    {
        var w = Of("jogos");
        var games = Games.Library(w, all: true);
        Heading("Sua estante", "Os jogos instalados chegam sozinhos. Clique numa capa para apagar ou acender o jogo na bandeja.");
        var shelf = new WrapPanel { Margin = new Thickness(-8, 0, -8, 0) };
        foreach (var g in games)
        {
            var on = !w.Hidden.Contains(g.Key);
            var added = g.Key.StartsWith("atalho:");
            var item = new Grid { Width = 128 };
            var t = new ToggleButton { Template = TileLook, IsChecked = on, Content = Tile(Ui.Cover(g, 104, Raised), g.Name, g.Source ?? (added ? "Adicionado" : "Neste PC")), FocusVisualStyle = null, Cursor = Cursors.Hand, ToolTip = g.Name };
            AutomationProperties.SetName(t, "Mostrar " + g.Name);
            OnToggle(t, v => { if (v) w.Hidden.Remove(g.Key); else w.Hidden.Add(g.Key); Changed(false); });
            item.Children.Add(t);
            if (added)
            {
                var x = Capsule(null, "Remover " + g.Name, () => { w.Shortcuts.Remove(g.File); w.Hidden.Remove(g.Key); Changed(); }, "\uE711");
                (x.HorizontalAlignment, x.VerticalAlignment, x.Padding, x.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(7), new Thickness(0, 6, 6, 0));
                item.Children.Add(x);
            }
            shelf.Children.Add(item);
        }
        shelf.Children.Add(AddTile("Adicionar jogo", () => Pick(w, "Escolha os jogos")));
        body.Children.Add(shelf);
    }

    static StackPanel Tile(FrameworkElement picture, string name, string? hint)
    {
        var p = new StackPanel { Width = 112 };
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        p.Children.Add(picture);
        var n = Label(name, 13, Ink, true);
        (n.TextTrimming, n.HorizontalAlignment, n.Margin) = (TextTrimming.CharacterEllipsis, HorizontalAlignment.Center, new Thickness(0, 7, 0, 0));
        p.Children.Add(n);
        if (hint == null) return p;
        var h = Label(hint, 12, Soft);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        p.Children.Add(h);
        return p;
    }

    Button AddTile(string name, Action click)
    {
        var g = new Grid { Width = 104, Height = 104 };
        g.Children.Add(new Rectangle { RadiusX = 21, RadiusY = 21, Stroke = Unlit, StrokeDashArray = [4, 3] });
        var plus = Symbol("\uE710", 26, Soft);
        (plus.Width, plus.HorizontalAlignment) = (40, HorizontalAlignment.Center);
        g.Children.Add(plus);
        var b = Bare(Tile(g, "Adicionar", null), name, click);
        (b.Width, b.Padding, b.VerticalAlignment) = (128, new Thickness(8), VerticalAlignment.Top);
        return b;
    }

    // ---- Atalhos ----
    void Shortcuts()
    {
        var w = Of("atalhos");
        Heading("A um clique", "Programas que abrem direto da barra. Você também pode arrastar um arquivo até a cápsula.");
        var shelf = new WrapPanel { Margin = new Thickness(-8, 0, -8, 0) };
        foreach (var path in w.Shortcuts.ToList())
        {
            var (name, i) = (Path.GetFileNameWithoutExtension(path), w.Shortcuts.IndexOf(path));
            var icon = new Border { Width = 104, Height = 104, CornerRadius = new CornerRadius(21), Background = Surface, BorderBrush = Edge, BorderThickness = new Thickness(1), Child = Ui.Sharp(new Image { Source = Native.ShellIcon(path, 96), Width = 52, Height = 52 }) };
            var tile = Tile(icon, name, null);
            tile.ToolTip = path;
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            void Tool(string glyph, string label, bool enabled, Action click)
            {
                var b = Capsule(null, label + name, () => { click(); Changed(); }, glyph);
                (b.Padding, b.Margin, b.IsEnabled) = (new Thickness(7), new Thickness(2, 0, 2, 0), enabled);
                tools.Children.Add(b);
            }
            void Swap(int to) => (w.Shortcuts[i], w.Shortcuts[to]) = (w.Shortcuts[to], w.Shortcuts[i]);
            Tool("\uE76B", "Mover para a esquerda: ", i > 0, () => Swap(i - 1));
            Tool("\uE711", "Remover atalho ", true, () => w.Shortcuts.Remove(path));
            Tool("\uE76C", "Mover para a direita: ", i < w.Shortcuts.Count - 1, () => Swap(i + 1));
            tile.Children.Add(tools);
            shelf.Children.Add(new Border { Width = 128, Padding = new Thickness(8), Child = tile });
        }
        shelf.Children.Add(AddTile("Adicionar atalho", () => Pick(w, "Escolha jogos ou programas")));
        body.Children.Add(shelf);
    }

    void Pick(WidgetConfig w, string title)
    {
        var dlg = new OpenFileDialog
        {
            Title = title, Multiselect = true, DereferenceLinks = false, Filter = "Programas e atalhos|*.exe;*.lnk;*.url|Todos os arquivos|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog(this) != true) return;
        w = Of(w.Type); // a configuração pode ter sido recarregada com a janela de arquivos aberta
        w.Shortcuts.AddRange(dlg.FileNames.Where(f => !w.Shortcuts.Contains(f)));
        Changed();
    }

    // ---- Peças ----
    static BitmapSource? wallpaper;
    static string? wallpaperPath;

    /// <summary>O papel de parede da pessoa; sem ele, um degradê escuro.</summary>
    static Brush Wallpaper()
    {
        var path = Native.WallpaperPath();
#if TESTE
        path = Path.Combine(Path.GetDirectoryName(Config.FilePath)!, "fundo.png"); // fotos do projeto sem o papel de parede de ninguém
#endif
        if (path != wallpaperPath)
        {
            (wallpaperPath, wallpaper) = (path, null);
            try
            {
                if (File.Exists(path))
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    (b.CacheOption, b.DecodePixelWidth, b.UriSource) = (BitmapCacheOption.OnLoad, 1200, new Uri(path));
                    b.EndInit();
                    b.Freeze();
                    wallpaper = b;
                }
            }
            catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or UriFormatException) { }
        }
        if (wallpaper == null) return Theme.Gradient("#3A4668", "#1B1E2E", 1);
        var brush = new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        return brush;
    }

    /// <summary>Cápsulas sobre o fundo em que elas vão ficar: o papel de parede ou, na barra de tarefas, ele escurecido.</summary>
    Border Scene(UIElement content, double round, double height, Brush edge, double line)
    {
        var inner = new Border { Child = content, CornerRadius = new CornerRadius(round - line) };
        if (cfg.Taskbar) inner.Background = Ui.Brush("#B816161C");
        return new Border { Child = inner, MinHeight = height, CornerRadius = new CornerRadius(round), Background = Wallpaper(), BorderBrush = edge, BorderThickness = new Thickness(line) };
    }

    static TextBlock Label(string text, double size, Brush color, bool strong = false, FontFamily? font = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, Foreground = color, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (font != null) t.FontFamily = font;
        return t;
    }

    static TextBlock Symbol(string code, double size, Brush color) => new()
    {
        Text = code, FontFamily = Ui.Symbols, FontSize = size, Foreground = color, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    static T Right<T>(T e) where T : FrameworkElement { DockPanel.SetDock(e, Dock.Right); return e; }
    static T Spaced<T>(T e) where T : FrameworkElement { e.Margin = new Thickness(0, 0, 8, 8); return e; }

    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    static readonly ControlTemplate ButtonLook = (ControlTemplate)XamlReader.Parse($@"<ControlTemplate {Ns} TargetType='Button'>
        <Border x:Name='b' Background='{{TemplateBinding Background}}' BorderBrush='{{TemplateBinding BorderBrush}}' BorderThickness='1' CornerRadius='18' Padding='{{TemplateBinding Padding}}'>
            <ContentPresenter HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#70FFFFFF'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='White'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.35'/></Trigger>
        </ControlTemplate.Triggers></ControlTemplate>");
    // Uma lâmpada: o ponto acende na cor da luz da janela
    static readonly ControlTemplate LampLook = (ControlTemplate)XamlReader.Parse($@"<ControlTemplate {Ns} TargetType='ToggleButton'>
        <Border x:Name='b' Background='#23232B' BorderBrush='#32323C' BorderThickness='1' CornerRadius='18' Padding='13,7,15,8'>
            <StackPanel Orientation='Horizontal'>
                <Grid Width='10' Height='10' Margin='0,1,9,0'>
                    <Ellipse x:Name='halo' Fill='{{DynamicResource Luz}}' Visibility='Hidden' Margin='-4'><Ellipse.Effect><BlurEffect Radius='9'/></Ellipse.Effect></Ellipse>
                    <Ellipse x:Name='dot' Fill='#52505E'/></Grid>
                <ContentPresenter VerticalAlignment='Center'/></StackPanel></Border>
        <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='dot' Property='Fill' Value='{{DynamicResource Luz}}'/><Setter TargetName='halo' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#70FFFFFF'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='White'/></Trigger>
        </ControlTemplate.Triggers></ControlTemplate>");
    // Capa de jogo: apagada fica escurecida
    static readonly ControlTemplate TileLook = (ControlTemplate)XamlReader.Parse($@"<ControlTemplate {Ns} TargetType='ToggleButton'>
        <Border x:Name='b' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' CornerRadius='24' Padding='7'>
            <ContentPresenter x:Name='c' Opacity='0.28'/></Border>
        <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#14FFFFFF'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='White'/></Trigger>
        </ControlTemplate.Triggers></ControlTemplate>");

    static Button Bare(object content, string name, Action click)
    {
        var b = new Button { Template = ButtonLook, Content = content, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = Ink, HorizontalContentAlignment = HorizontalAlignment.Center, FocusVisualStyle = null, Cursor = Cursors.Hand };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    static Button Capsule(string? text, string name, Action click, string? glyph = null)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null) p.Children.Add(Symbol(glyph, 12, Ink));
        if (text != null) p.Children.Add(Label(text, 13, Ink));
        if (glyph != null && text != null) ((TextBlock)p.Children[1]).Margin = new Thickness(8, 0, 0, 1);
        var b = Bare(p, name, click);
        (b.Background, b.BorderBrush, b.ToolTip, b.VerticalAlignment) = (Raised, Edge, text == null || glyph != null ? name : null, VerticalAlignment.Center);
        b.Padding = text == null ? new Thickness(10) : new Thickness(15, 6, 15, 8);
        return b;
    }

    static ToggleButton Lamp(string text, string name, bool value, Action<bool> set)
    {
        var t = new ToggleButton { Template = LampLook, IsChecked = value, Content = Label(text, 13, Ink), FocusVisualStyle = null, Cursor = Cursors.Hand };
        AutomationProperties.SetName(t, name);
        OnToggle(t, set);
        return t;
    }

    /// <summary>Checked e não Click: leitores de tela mudam a chave sem gerar um clique.</summary>
    static void OnToggle(ToggleButton t, Action<bool> set)
    {
        t.Checked += (_, _) => set(true);
        t.Unchecked += (_, _) => set(false);
    }
}

/// <summary>Como o WrapPanel, mas com cada linha centralizada.</summary>
sealed class CenteredWrap : Panel
{
    List<(List<UIElement> Items, Size Size)> Lines(double width)
    {
        var lines = new List<(List<UIElement>, Size)>();
        var line = new List<UIElement>();
        double w = 0, h = 0;
        foreach (UIElement e in InternalChildren)
        {
            if (line.Count > 0 && w + e.DesiredSize.Width > width + 0.5)
            {
                lines.Add((line, new Size(w, h)));
                (line, w, h) = (new List<UIElement>(), 0, 0);
            }
            line.Add(e);
            (w, h) = (w + e.DesiredSize.Width, Math.Max(h, e.DesiredSize.Height));
        }
        if (line.Count > 0) lines.Add((line, new Size(w, h)));
        return lines;
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement e in InternalChildren) e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var lines = Lines(available.Width);
        return new Size(lines.Count == 0 ? 0 : lines.Max(l => l.Size.Width), lines.Sum(l => l.Size.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        foreach (var (items, size) in Lines(final.Width))
        {
            var x = Math.Max(0, (final.Width - size.Width) / 2);
            foreach (var e in items)
            {
                e.Arrange(new Rect(x, y, e.DesiredSize.Width, size.Height));
                x += e.DesiredSize.Width;
            }
            y += size.Height;
        }
        return final;
    }
}

static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "LumeWidget";
    public static void MigrateOldName()
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (k.GetValue("BarraDeWidgets") == null) return;
        k.SetValue(Name, Command);
        k.DeleteValue("BarraDeWidgets", false);
    }
    static string Command => $"\"{Environment.ProcessPath}\"";
    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) as string == Command; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        }
    }
}
