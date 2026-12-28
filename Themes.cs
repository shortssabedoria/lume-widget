using System.Windows.Media.Effects;

namespace LumeWidget;

/// <summary>Aparência da barra. Para criar um tema novo, acrescente uma linha em All.</summary>
public record Theme(string Id, string Name, string Top, string Bottom, string BorderTop, string BorderBottom, double Opacity)
{
    public string Text = "#FFFFFF", Dim = "#93A1B8", Track = "#33FFFFFF";
    /// <summary>Cor dos rótulos e anéis. Null = cada widget usa a sua.</summary>
    public string? Accent;
    /// <summary>Sombra no texto em vez de na cápsula: mantém a leitura em fundos bem transparentes.</summary>
    public bool TextShadow;
    /// <summary>Borda e brilho na cor de cada widget.</summary>
    public bool Glow;
    /// <summary>Fundo dos cards nos temas transparentes, mais fechado para o texto continuar legível. Null = o mesmo da cápsula.</summary>
    public string? Card;
    public bool Light => Id == "claro";

    public static readonly Theme[] All =
    {
        new("azul", "Azul noite", "#142038", "#142038", "#26FFFFFF", "#26FFFFFF", 0.72),
        new("glass", "Glass", "#8CFFFFFF", "#24FFFFFF", "#D9FFFFFF", "#40FFFFFF", 0.7) { Dim = "#E3EBF7", Track = "#4DFFFFFF", TextShadow = true, Accent = "#D6F1FF", Card = "#D93A4A63" },
        new("translucido", "Translúcido", "#000000", "#000000", "#1FFFFFFF", "#1FFFFFFF", 0.2) { Dim = "#D5DDEA", Track = "#40FFFFFF", TextShadow = true, Accent = "#A8DBFF", Card = "#D110141C" },
        new("vermelho", "Vermelho", "#7A1220", "#3D0710", "#66FF8A94", "#26FF8A94", 0.85) { Dim = "#E0A9AF", Accent = "#FF8A94" },
        new("preto", "Preto", "#0A0A0C", "#0A0A0C", "#1FFFFFFF", "#1FFFFFFF", 0.95) { Dim = "#9A9AA2" },
        new("claro", "Claro", "#FFFFFF", "#EEF2F8", "#FFFFFF", "#33000000", 0.9) { Text = "#1B2436", Dim = "#56617A", Track = "#26000000", Accent = "#1F5FBF" },
        new("neon", "Neon", "#07070F", "#07070F", "#FFFFFF", "#FFFFFF", 0.85) { Dim = "#A3A3C2", Glow = true },
        new("translucido-neon", "Translúcido Neon", "#000000", "#000000", "#FFFFFF", "#FFFFFF", 0.25) { Dim = "#D5DDEA", Track = "#40FFFFFF", TextShadow = true, Glow = true, Card = "#D90A0A14" },
    };

    public static Theme Get(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public string AccentFor(WidgetConfig w) => w.Color ?? Accent ?? WidgetCatalog.Find(w.Type)!.Color;

    /// <summary>Desenha uma cápsula neste tema.</summary>
    public Pill Pill(FrameworkElement child, double opacity, string accent) => new(this, child, opacity, accent);

    public static LinearGradientBrush Gradient(string top, string bottom, double opacity)
    {
        var b = new LinearGradientBrush(Ui.Brush(top).Color, Ui.Brush(bottom).Color, 90) { Opacity = opacity };
        b.Freeze();
        return b;
    }
}

/// <summary>
/// Cápsula em camadas. Um efeito do WPF transforma em imagem tudo o que está dentro dele e embaça o texto,
/// por isso brilho e sombra ficam atrás, e o conteúdo vai por cima sem efeito nenhum.
/// </summary>
public sealed class Pill : Grid
{
    readonly Border back;
    readonly Theme theme;
    public FrameworkElement Content { get; }

    public Pill(Theme t, FrameworkElement content, double opacity, string accent)
    {
        (Content, theme) = (content, t);
        Height = 38;
        Margin = new Thickness(5, 0, 5, 0);
        var glow = Ui.Brush(accent);
        var line = t.Glow ? (Brush)glow : Theme.Gradient(t.BorderTop, t.BorderBottom, 1);
        var round = new CornerRadius(19);
        back = new Border { CornerRadius = round, Background = Theme.Gradient(t.Top, t.Bottom, opacity), BorderBrush = line, BorderThickness = new Thickness(1) };
        back.Effect = t.Glow ? new DropShadowEffect { BlurRadius = 11, ShadowDepth = 0, Opacity = 0.8, Color = glow.Color }
            : t.TextShadow ? null : new DropShadowEffect { BlurRadius = 9, ShadowDepth = 1.5, Opacity = 0.35 };
        Children.Add(back);
        if (t.Glow) Children.Add(new Border { CornerRadius = round, BorderBrush = line, BorderThickness = new Thickness(1) }); // borda nítida sobre o brilho
        if (t.TextShadow)
            Children.Add(new System.Windows.Shapes.Rectangle
            {
                // Silhueta preta e borrada do conteúdo, 1 px abaixo dele
                Fill = Brushes.Black, Opacity = 0.75, IsHitTestVisible = false, OpacityMask = new VisualBrush(content) { Stretch = Stretch.None },
                Effect = new BlurEffect { Radius = 3 }, RenderTransform = new TranslateTransform(0, 1)
            });
        Children.Add(content);
        Inset = 9;
    }

    /// <summary>Muda só a opacidade do fundo.</summary>
    public void Fade(double opacity) => back.Background = Theme.Gradient(theme.Top, theme.Bottom, opacity);

    /// <summary>Espaço entre a borda e o conteúdo.</summary>
    public double Inset
    {
        set { foreach (FrameworkElement e in Children) if (e == Content || e is System.Windows.Shapes.Rectangle) e.Margin = new Thickness(value + 1, 0, value + 1, 0); }
    }
}

/// <summary>Moldura dos cards e da janelinha de volume, no mesmo tema das cápsulas.</summary>
public sealed class CardBox : Grid
{
    /// <summary>Folga em volta para o brilho e a sombra não serem cortados.</summary>
    public const double Room = 10;
    readonly Border inner;

    public CardBox(Theme t, string accent, UIElement content, Thickness padding)
    {
        Margin = new Thickness(Room);
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        var round = new CornerRadius(14);
        var glow = Ui.Brush(accent);
        var line = t.Glow ? (Brush)glow : Theme.Gradient(t.BorderTop, t.BorderBottom, 1);
        Children.Add(new Border
        {
            CornerRadius = round, Background = t.Card != null ? Ui.Brush(t.Card) : Theme.Gradient(t.Top, t.Bottom, 0.96),
            Effect = t.Glow ? new DropShadowEffect { BlurRadius = 14, ShadowDepth = 0, Opacity = 0.7, Color = glow.Color }
                : new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1.5, Opacity = 0.4 }
        });
        if (t.Id == "glass") Children.Add(new Border { CornerRadius = round, Background = Theme.Gradient(t.Top, t.Bottom, 0.35) }); // reflexo do vidro
        inner = new Border { CornerRadius = round, BorderBrush = line, BorderThickness = new Thickness(1), Padding = padding, Child = content };
        Children.Add(inner);
    }

    public UIElement Content { set => inner.Child = value; }
}
