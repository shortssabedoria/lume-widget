using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace LumeWidget;

sealed class MediaWidget : Widget
{
    TextBlock song = null!, play = null!;
    const double NameRoom = 78;
    Image? icon;
    TextBlock? app;
    bool settled;
    Button toggle = null!;

    protected override void Build()
    {
        if (On("app"))
        {
            // De onde vem o som: o ícone aparece sempre; o nome, quando couber
            icon = Add(Ui.Sharp(new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }));
            app = Text("Mídia", Accent);
            if (Above) (app.Width, app.TextTrimming) = (NameRoom, TextTrimming.CharacterEllipsis);
            if (Compact > 0) app.Visibility = Visibility.Collapsed;
        }
        song = MakeText("", null, false);
        (song.Width, song.TextTrimming, song.FontWeight) = (Compact switch { 0 => 150, 1 => 110, _ => 80 }, TextTrimming.CharacterEllipsis, FontWeights.Normal);
        Add(Ui.FlatButton(song, "O que está tocando", Players.Switch));
        Add(Ui.FlatButton(Glyph("\uE892", 12), "Anterior", Players.Previous));
        play = Glyph("\uE768", 12);
        toggle = Add(Ui.FlatButton(play, "Tocar ou pausar", Players.Toggle));
        Add(Ui.FlatButton(Glyph("\uE893", 12), "Próxima", Players.Next));
        Players.Changed += Show;
        Players.Start();
        Show();
    }

    public override void Detach() { base.Detach(); Players.Changed -= Show; }
    public override double Grow(double extra)
    {
        var used = Math.Clamp(extra, 0, 180 - song.Width);
        song.Width += used;
        if (app is { Visibility: Visibility.Collapsed } && extra - used >= NameRoom + 8)
        {
            app.Visibility = Visibility.Visible;
            used += NameRoom + 8;
        }
        return used;
    }

    /// <summary>Até aqui tudo ocupou o tamanho máximo, para a conta do espaço valer com qualquer música. Agora encolhe para o que está tocando.</summary>
    public override void Settle()
    {
        (song.MaxWidth, song.Width) = (song.Width, double.NaN);
        if (app != null && Above) (app.MaxWidth, app.Width) = (app.Width, double.NaN);
        settled = true;
        Show();
    }

    protected override FrameworkElement? Card(Snapshot s)
    {
        if (Players.Current is not { } t) return null;
        const double width = 270;
        var p = new StackPanel { Width = width };
        if (t.Cover is { } c)
            p.Children.Add(new Border
            {
                // Capa quadrada ou imagem larga de vídeo: mantém a proporção
                Height = Math.Clamp(width * c.PixelHeight / c.PixelWidth, 90, width), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 10),
                Background = new ImageBrush(c) { Stretch = Stretch.UniformToFill }
            });
        else if (t.Icon != null) // o player não enviou imagem
            p.Children.Add(new Border
            {
                Height = 110, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 10), Background = TrackColor,
                Child = new Image { Source = t.Icon, Width = 64, Height = 64 }
            });
        var name = CardText(t.Title, 15, true);
        (name.TextWrapping, name.MaxHeight) = (TextWrapping.Wrap, 42);
        p.Children.Add(name);
        if (t.Artist != "") p.Children.Add(Line(t.Artist));
        if (t.Album != "" && t.Album != t.Title) p.Children.Add(Line(t.Album));
        if (Players.Timeline() is { } time)
        {
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 10, 0, 0) };
            bar.Children.Add(new Border { Background = TrackColor, CornerRadius = new CornerRadius(2) });
            bar.Children.Add(new Border { Background = Accent, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = width * (time.Position / time.Duration) });
            p.Children.Add(bar);
            p.Children.Add(Line($"{Clock(time.Position)} / {Clock(time.Duration)}"));
        }
        p.Children.Add(Line($"{t.App} · {(t.Playing ? "Tocando" : "Pausado")}"));
        if (Players.Count > 1) p.Children.Add(Line("Clique no título para ver outro player"));
        return p;
    }

    TextBlock Line(string text) { var l = CardText(text, 12.5, false); l.Margin = new Thickness(0, 4, 0, 0); return l; }
    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    void Show()
    {
        var t = Players.Current;
        if (app != null) app.Text = t?.App ?? "Mídia";
        if (icon != null)
        {
            icon.Source = t?.Icon;
            icon.Visibility = t?.Icon == null && settled ? Visibility.Collapsed : Visibility.Visible;
        }
        song.Text = t == null ? "Nada tocando" : On("artista") && t.Artist != "" ? $"{t.Title} – {t.Artist}" : t.Title;
        song.Opacity = t == null ? 0.6 : 1;
        play.Text = t is { Playing: true } ? "\uE769" : "\uE768";
        AutomationProperties.SetName(toggle, t is { Playing: true } ? "Pausar" : "Tocar");
        RefreshCard();
    }
}

sealed class VolumeWidget : Widget
{
    TextBlock icon = null!, level = null!;
    Slider? slider;
    bool updating;

    protected override void Build()
    {
        icon = Glyph("\uE995", 15);
        Add(Ui.FlatButton(icon, "Ligar ou desligar o som", () => Audio.Muted = !Audio.Muted));
        level = MakeNumber("00%");
        Add(Ui.FlatButton((Grid)level.Parent, "Volume (ou use a roda do mouse)", TogglePopup));
        if (On("saida") && Compact < 1) Add(Ui.FlatButton(Glyph("\uE7F5", 15), "Trocar a saída de som", TogglePopup));
        Row.Background = Brushes.Transparent; // para a roda do mouse valer também entre os botões
        Row.MouseWheel += (_, e) => { Audio.Level = Math.Round((Audio.Level ?? 0) + Math.Sign(e.Delta) * 2); e.Handled = true; };
        Audio.Changed += Show;
        Audio.Refresh();
        Show();
    }

    public override void Detach() { base.Detach(); Audio.Changed -= Show; }
    protected override FrameworkElement? Card(Snapshot s) => Details(Audio.CurrentName ?? "Nenhuma saída de som",
        ("Volume", Percent(Audio.Level)), ("Som", Audio.Muted ? "Desligado" : "Ligado"),
        ("Roda do mouse", "ajusta"), ("Clique na %", "troca a saída"));
    protected override void Update(Snapshot s) => Audio.Refresh();

    void Show()
    {
        var v = Audio.Level;
        var muted = Audio.Muted;
        level.Text = Percent(v);
        level.Opacity = muted ? 0.5 : 1;
        icon.Text = muted ? "\uE74F" : v switch { null or < 1 => "\uE992", < 34 => "\uE993", < 67 => "\uE994", _ => "\uE995" };
        RefreshCard();
        if (slider == null) return;
        updating = true;
        slider.Value = v ?? 0;
        updating = false;
    }

    protected override void CloseTray() { base.CloseTray(); slider = null; }

    void TogglePopup()
    {
        if (TrayOpen) { CloseTray(); return; }
        var panel = new StackPanel { Width = 300 };
        panel.Resources.MergedDictionaries.Add(Ui.Fluent(Light));
        foreach (var key in new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed" })
            panel.Resources[key] = Accent;
        slider = new Slider { Maximum = 100, SmallChange = 2, LargeChange = 10, IsMoveToPointEnabled = true, Margin = new Thickness(6, 0, 6, 8) };
        AutomationProperties.SetName(slider, "Volume");
        slider.ValueChanged += (_, e) => { if (!updating) Audio.Level = Math.Round(e.NewValue); };
        panel.Children.Add(slider);
        foreach (var o in Audio.Outputs())
        {
            var current = o.Id == Audio.CurrentId;
            var line = new DockPanel { Width = 290, Height = 28 };
            line.Children.Add(new TextBlock { Text = current ? "\uE73E" : "", FontFamily = Ui.Symbols, Width = 26, Foreground = TextColor, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center });
            line.Children.Add(new TextBlock { Text = o.Name, Foreground = TextColor, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(Ui.FlatButton(line, o.Name, () => { CloseTray(); if (!current) Audio.Select(o.Id); }));
        }
        var mine = slider;
        OpenTray(panel, new Thickness(8, 12, 8, 8)); // fecha a anterior, o que limpa o slider
        slider = mine;
        Show();
    }
}
