using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LumeWidget;

/// <summary>
/// Cápsula "Jogos". O clique abre a bandeja: um anel de luz com o último jogo e os outros embaixo.
/// A luz tem a cor da capa e vai para o jogo que estiver sob o mouse.
/// </summary>
sealed class GamesWidget : Widget
{
    const double Wide = 440, Cell = 84;
    const int Columns = 5, Rows = 3;

    protected override void Build()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph("\uE7FC", 16);
        icon.Foreground = Accent;
        p.Children.Add(icon);
        p.Children.Add(MakeText("Jogos", null, false));
        if (Compact < 2)
        {
            var arrow = Glyph(Above ? "\uE70E" : "\uE70D", 9);
            arrow.Width = 12;
            p.Children.Add(arrow);
        }
        Add(Ui.FlatButton(p, "Jogos", () => { if (TrayOpen) CloseTray(); else Open(); }));
        Games.Changed += Redraw;
        Games.Refresh();
    }

    public override void Detach() { base.Detach(); Games.Changed -= Redraw; }

    void Open()
    {
        Games.Refresh(); // o que mudou desde a última vez aparece com a bandeja já aberta
        OpenTray(Content(), new Thickness(0));
    }
    void Redraw() { if (TrayOpen) TrayContent = Content(); }

    FrameworkElement Content()
    {
        var games = Games.Library(Cfg);
        var body = new StackPanel { Margin = new Thickness(0, 20, 0, 16) };
        var root = new Grid { Width = Wide };

        if (games.Count == 0) body.Children.Add(Nothing());
        else
        {
            var stage = new Stage(this, games[0]);
            root.Children.Add(stage.Halo);
            body.Children.Add(stage.View);
            if (games.Count > 1) body.Children.Add(Shelf(games, stage));
        }

        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        if (On("modo")) foot.Children.Add(ModeLamp());
        foot.Children.Add(Capsule(Label(games.Count == 0 ? "Adicionar jogos" : "Escolher jogos"), "Escolher jogos", TrackColor, () => { CloseTray(); OpenSettings?.Invoke("jogos"); }));
        body.Children.Add(foot);
        root.Children.Add(body);
        return root;
    }

    void Play(Game g)
    {
        CloseTray();
        Cfg.Played[g.Key] = DateTimeOffset.Now.ToUnixTimeSeconds();
        Save?.Invoke();
        Ui.Open(g.File, g.Args);
    }

    /// <summary>Os jogos em anéis apagados. O que está sob o mouse acende e vai para o palco.</summary>
    FrameworkElement Shelf(List<Game> games, Stage stage)
    {
        var rings = new CenteredWrap { Width = Cell * Columns, Background = Brushes.Transparent };
        var lit = new Action<bool>[games.Count];
        var now = 0;
        void Light(int i)
        {
            if (i == now) return;
            lit[now](false);
            lit[now = i](true);
            stage.Show(games[i], i > 0);
        }
        for (var i = 0; i < games.Count; i++)
        {
            var (g, index) = (games[i], i);
            var ring = new Ellipse();
            var aura = Aura(LightOf(g), 58, 8, 150, out _);
            var on = Frozen(LightOf(g));
            lit[i] = yes => (ring.Stroke, ring.StrokeThickness, aura.Visibility) = (yes ? on : TrackColor, yes ? 2.5 : 1.5, yes ? Visibility.Visible : Visibility.Hidden);
            lit[i](i == 0);

            var picture = new Grid { Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center };
            picture.Children.Add(aura);
            picture.Children.Add(ring);
            picture.Children.Add(Round(g, 48));
            var name = CardText(g.Name, 11.5, false);
            (name.TextAlignment, name.TextWrapping, name.MaxHeight, name.Margin) = (TextAlignment.Center, TextWrapping.Wrap, 32, new Thickness(0, 5, 0, 0)); // até duas linhas
            var item = new StackPanel { Width = Cell - 8, Margin = new Thickness(4, 6, 4, 4) };
            item.Children.Add(picture);
            item.Children.Add(name);
            var b = Bare(item, g.Name, () => Play(g));
            b.VerticalAlignment = VerticalAlignment.Top; // anéis alinhados mesmo com nomes de duas linhas
            b.MouseEnter += (_, _) => Light(index);
            rings.Children.Add(b);
        }
        rings.MouseLeave += (_, _) => Light(0); // a caminho do "Jogar", o palco volta para o último jogo

        var scrolls = games.Count > Columns * Rows;
        var scroll = new ScrollViewer
        {
            Content = rings, Focusable = false, Margin = new Thickness(0, 14, 0, 0), MaxHeight = 105 * Rows + 30, // a pontinha da próxima linha avisa que tem mais
            VerticalScrollBarVisibility = scrolls ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        scroll.Resources.MergedDictionaries.Add(Ui.Fluent(this.Light));
        return scroll;
    }

    FrameworkElement Nothing()
    {
        var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var ring = new Grid { Width = 72, Height = 72 };
        ring.Children.Add(new Ellipse { Stroke = TrackColor, StrokeThickness = 3 });
        var icon = Glyph("\uE7FC", 26);
        (icon.Foreground, icon.HorizontalAlignment, icon.VerticalAlignment, icon.Margin, icon.Width) = (CardText("", 1, false).Foreground, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0), double.NaN);
        ring.Children.Add(icon);
        p.Children.Add(ring);
        var title = CardText("Nenhum jogo aceso", 17, true);
        (title.HorizontalAlignment, title.Margin) = (HorizontalAlignment.Center, new Thickness(0, 12, 0, 2));
        p.Children.Add(title);
        var hint = CardText("Acenda ou adicione jogos na sua estante.", 12.5, false);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        p.Children.Add(hint);
        return p;
    }

    /// <summary>O Modo de Jogo do Windows como uma lâmpada: ponto aceso = ligado.</summary>
    FrameworkElement ModeLamp()
    {
        var on = GameMode.On;
        var dot = new Grid { Width = 9, Height = 9, Margin = new Thickness(0, 1, 9, 0) };
        if (on) dot.Children.Add(new Ellipse { Fill = Accent, Margin = new Thickness(-3), Effect = new BlurEffect { Radius = 8 } });
        dot.Children.Add(new Ellipse { Fill = on ? Accent : null, Stroke = on ? null : CardText("", 1, false).Foreground, StrokeThickness = 1.5 });
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(dot);
        p.Children.Add(Label("Modo de Jogo"));
        var b = Capsule(p, on ? "Desligar o Modo de Jogo" : "Ligar o Modo de Jogo", TrackColor, () => { GameMode.On = !on; Redraw(); });
        b.ToolTip = on ? "Modo de Jogo do Windows: ligado" : "Modo de Jogo do Windows: desligado";
        b.Margin = new Thickness(0, 0, 8, 0);
        return b;
    }

    TextBlock Label(string text)
    {
        var t = CardText(text, 12.5, true);
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    static Button Capsule(UIElement content, string name, Brush back, Action click)
    {
        var skin = new Border { Background = back, CornerRadius = new CornerRadius(16), Padding = new Thickness(15, 6, 15, 8), Child = content };
        var b = Bare(skin, name, click);
        b.MouseEnter += (_, _) => skin.Opacity = 0.8;
        b.MouseLeave += (_, _) => skin.Opacity = 1;
        return b;
    }

    /// <summary>Botão sem desenho próprio: só o conteúdo.</summary>
    static Button Bare(UIElement content, string name, Action click)
    {
        var skin = new FrameworkElementFactory(typeof(Border));
        skin.SetValue(Border.BackgroundProperty, Brushes.Transparent); // para o clique valer também entre os desenhos
        skin.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var b = new Button { Content = content, Cursor = Cursors.Hand, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Template = new ControlTemplate(typeof(Button)) { VisualTree = skin } };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Capa redonda; ícones ficam inteiros sobre um fundo leve.</summary>
    FrameworkElement Round(Game g, double size)
    {
        var disc = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var fill = g is { Photo: true, Image: not null } ? new ImageBrush(g.Image) { Stretch = Stretch.UniformToFill } : TrackColor;
        var circle = new Ellipse { Fill = fill };
        RenderOptions.SetBitmapScalingMode(circle, BitmapScalingMode.HighQuality);
        disc.Children.Add(circle);
        if (g.Image == null) disc.Children.Add(new TextBlock { Text = "\uE7FC", FontFamily = Ui.Symbols, FontSize = size * 0.45, Foreground = TextColor, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        else if (!g.Photo) disc.Children.Add(Ui.Sharp(new Image { Source = g.Image, Width = size * 0.66, Height = size * 0.66 }));
        return disc;
    }

    /// <summary>
    /// Brilho em volta de um anel, feito com degradê. Um efeito de desfoque ficaria igual,
    /// mas a placa de vídeo o refaria a cada quadro enquanto a luz muda.
    /// </summary>
    static Ellipse Aura(Color c, double ring, double reach, byte alpha, out (GradientStop Stop, byte Alpha)[] stops)
    {
        var radius = ring / 2 + reach;
        GradientStop At(double distance, double strength) => new(Dim(c, (byte)(alpha * strength)), Math.Max(0, distance / radius));
        var edge = ring / 2 - 2;
        var list = new[] { (edge - reach, 0.0), (edge - reach * 0.4, 0.3), (edge, 1.0), (edge + reach * 0.45, 0.32), (radius, 0.0) };
        stops = list.Select(x => (At(x.Item1, x.Item2), (byte)(alpha * x.Item2))).ToArray();
        return new Ellipse { Margin = new Thickness(-reach), IsHitTestVisible = false, Fill = new RadialGradientBrush(new GradientStopCollection(stops.Select(x => x.Stop))) };
    }

    static Color Dim(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static double Brightness(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    static readonly Dictionary<BitmapSource, Color?> tones = new();

    /// <summary>A luz do jogo: a cor que mais aparece na capa, ajustada para se destacar no tema.</summary>
    Color LightOf(Game g)
    {
        var tone = ((SolidColorBrush)Accent).Color;
        if (g.Image != null)
        {
            if (!tones.TryGetValue(g.Image, out var found)) tones[g.Image] = found = Tone(g.Image);
            tone = found ?? tone;
        }
        var target = Light ? Colors.Black : Colors.White;
        for (var i = 0; i < 40 && (Light ? Brightness(tone) > 120 : Brightness(tone) < 135); i++)
        {
            byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * 0.08);
            tone = Color.FromRgb(Mix(tone.R, target.R), Mix(tone.G, target.G), Mix(tone.B, target.B));
        }
        return tone;
    }

    /// <summary>Soma os pontos por matiz, com mais peso para os vivos. Null = imagem sem cor.</summary>
    static Color? Tone(BitmapSource image)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(24.0 / image.PixelWidth, 24.0 / image.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var (w, h) = (small.PixelWidth, small.PixelHeight);
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        var sums = new double[12, 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2], max = Math.Max(r, Math.Max(g, b)), span = max - Math.Min(r, Math.Min(g, b));
            if (span < 25) continue;
            var hue = max == r ? (g - b) / span + 6 : max == g ? (b - r) / span + 2 : (r - g) / span + 4;
            var weight = span / max * span * px[i + 3];
            var k = (int)(hue * 2) % 12;
            sums[k, 0] += r * weight; sums[k, 1] += g * weight; sums[k, 2] += b * weight; sums[k, 3] += weight;
        }
        var best = Enumerable.Range(0, 12).MaxBy(k => sums[k, 3]);
        var total = sums[best, 3];
        if (total < 1) return null;
        // A média sai meio cinza: abre a cor até o máximo e afasta os outros canais dele
        var top = Math.Max(sums[best, 0], Math.Max(sums[best, 1], sums[best, 2]));
        byte Vivid(int channel) => (byte)Math.Clamp(255 - (1 - sums[best, channel] / top) * 255 * 1.3, 0, 255);
        return Color.FromRgb(Vivid(0), Vivid(1), Vivid(2));
    }

    /// <summary>"Steam · jogado ontem"</summary>
    string About(Game g)
    {
        var played = Math.Max(g.Played, Cfg.Played.GetValueOrDefault(g.Key));
        var from = g.Source ?? "Neste PC";
        if (played <= 0) return from;
        var days = (DateTime.Today - DateTimeOffset.FromUnixTimeSeconds(played).LocalDateTime.Date).Days;
        return from + " · jogado " + days switch { <= 0 => "hoje", 1 => "ontem", < 30 => $"há {days} dias", < 60 => "há um mês", < 365 => $"há {days / 30} meses", _ => "há mais de um ano" };
    }

    /// <summary>O jogo em destaque: anel aceso, nome e "Jogar", com a luz se espalhando pela bandeja.</summary>
    sealed class Stage
    {
        public readonly DockPanel View = new() { Margin = new Thickness(22, 0, 22, 0) };
        public readonly Border Halo;
        readonly GamesWidget owner;
        readonly SolidColorBrush lamp;
        readonly (GradientStop Stop, byte Alpha)[] stops;
        readonly Border cover = new();
        readonly TextBlock kicker, name, about, play;
        Game shown;

        public Stage(GamesWidget owner, Game first)
        {
            (this.owner, shown) = (owner, first);
            var c = owner.LightOf(first);
            lamp = new SolidColorBrush(c);
            var (near, far) = (new GradientStop(Dim(c, 105), 0), new GradientStop(Dim(c, 0), 1));
            var aura = Aura(c, 104, 16, 170, out var around);
            stops = [(near, 105), (far, 0), .. around];
            Halo = new Border
            {
                CornerRadius = new CornerRadius(13), IsHitTestVisible = false,
                Background = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(74, 72), GradientOrigin = new Point(74, 72), RadiusX = 360, RadiusY = 190, GradientStops = { near, far } }
            };

            var ring = new Grid { Width = 104, Height = 104 };
            ring.Children.Add(aura);
            ring.Children.Add(new Ellipse { Stroke = lamp, StrokeThickness = 4 });
            ring.Children.Add(cover);
            View.Children.Add(ring);

            kicker = owner.CardText("", 12, false);
            name = owner.CardText("", 21, true);
            name.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
            about = owner.CardText("", 12.5, false);
            play = owner.Label("Jogar");
            var text = new StackPanel { Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(kicker);
            text.Children.Add(name);
            text.Children.Add(about);
            var inside = new StackPanel { Orientation = Orientation.Horizontal };
            var arrow = new TextBlock { Text = "\uF5B0", FontFamily = Ui.Symbols, FontSize = 11, Margin = new Thickness(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            arrow.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = play });
            inside.Children.Add(arrow);
            inside.Children.Add(play);
            var go = Capsule(inside, "Jogar", lamp, () => owner.Play(shown));
            (go.HorizontalAlignment, go.Margin) = (HorizontalAlignment.Left, new Thickness(0, 9, 0, 0));
            text.Children.Add(go);
            View.Children.Add(text);
            Fill(first, false);
        }

        void Fill(Game g, bool visiting)
        {
            shown = g;
            cover.Child = owner.Round(g, 88);
            kicker.Text = visiting ? "Clique para jogar" : g.Played > 0 || owner.Cfg.Played.ContainsKey(g.Key) ? "Continuar" : "Que tal este?";
            (name.Text, about.Text) = (g.Name, owner.About(g));
            play.Foreground = Ui.Brush(Brightness(owner.LightOf(g)) > 125 ? "#0B1520" : "#FFFFFF");
        }

        /// <summary>A luz passa para outro jogo.</summary>
        public void Show(Game g, bool visiting)
        {
            Fill(g, visiting);
            var c = owner.LightOf(g);
            var time = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 150 : 0);
            void To(Animatable target, DependencyProperty property, Color color)
            {
                var a = new ColorAnimation(color, time);
                Timeline.SetDesiredFrameRate(a, 30); // sem isto, seguiria os 144 ou 165 Hz do monitor
                target.BeginAnimation(property, a);
            }
            To(lamp, SolidColorBrush.ColorProperty, c);
            foreach (var (stop, alpha) in stops) To(stop, GradientStop.ColorProperty, Dim(c, alpha));
        }
    }
}
