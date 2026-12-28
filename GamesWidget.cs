using System.Windows.Automation;

namespace LumeWidget;

/// <summary>Cápsula "Jogos": o clique abre a bandeja com a biblioteca.</summary>
sealed class GamesWidget : Widget
{
    const double Tile = 214;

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
        OpenTray(Content(), new Thickness(16, 14, 16, 12));
    }
    void Redraw() { if (TrayOpen) TrayContent = Content(); }

    FrameworkElement Content()
    {
        var games = Games.Library(Cfg);
        var root = new StackPanel { Width = Tile * 2 };

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titles = new StackPanel();
        titles.Children.Add(CardText("Bora jogar?", 18, true));
        titles.Children.Add(CardText(games.Count == 1 ? "1 jogo na biblioteca" : $"{games.Count} jogos na biblioteca", 12, false));
        head.Children.Add(titles);
        var edit = Chip("Personalizar", TrackColor, TextColor, () => { CloseTray(); OpenSettings?.Invoke("jogos"); });
        DockPanel.SetDock(edit, Dock.Right);
        head.Children.Add(edit);
        head.Children.Add(Wave());
        root.Children.Add(head);

        if (games.Count == 0)
        {
            var none = CardText("Nenhum jogo para mostrar. Clique em Personalizar para escolher ou adicionar.", 13, false);
            (none.TextWrapping, none.Margin) = (TextWrapping.Wrap, new Thickness(0, 10, 0, 20));
            root.Children.Add(none);
        }
        else
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var g in games) grid.Children.Add(Item(g));
            var scroll = new ScrollViewer
            {
                Content = grid, MaxHeight = 54 * 7, VerticalScrollBarVisibility = games.Count > 14 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled, Focusable = false,
                Margin = new Thickness(-6, 0, -6, 0)
            };
            scroll.Resources.MergedDictionaries.Add(Ui.Fluent(Light));
            root.Children.Add(scroll);
        }

        if (On("modo"))
        {
            root.Children.Add(new Border { Height = 1, Background = TrackColor, Margin = new Thickness(-16, 10, -16, 10) });
            var foot = new DockPanel { LastChildFill = false };
            var label = CardText("Modo de Jogo do Windows", 13, true);
            label.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(label);
            foreach (var on in new[] { false, true })
            {
                var chosen = GameMode.On == on;
                var b = Chip(on ? "ON" : "OFF", chosen ? Accent : TrackColor, chosen ? Ui.Brush(Light ? "#FFFFFF" : "#0B1520") : TextColor, () => { GameMode.On = on; Redraw(); });
                AutomationProperties.SetName(b, on ? "Ligar o Modo de Jogo" : "Desligar o Modo de Jogo");
                b.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(b, Dock.Right);
                foot.Children.Add(b);
            }
            root.Children.Add(foot);
        }
        return root;
    }

    static Button Chip(string text, Brush back, Brush color, Action click)
    {
        var b = Ui.FlatButton(new Border
        {
            Background = back, CornerRadius = new CornerRadius(8), Padding = new Thickness(13, 6, 13, 7),
            Child = new TextBlock { Text = text, Foreground = color, FontSize = 12.5, FontWeight = FontWeights.SemiBold }
        }, text, click);
        (b.ToolTip, b.VerticalAlignment) = (null, VerticalAlignment.Center);
        return b;
    }

    Button Item(Game g)
    {
        var row = new DockPanel { Width = Tile - 12, Height = 44 };
        row.Children.Add(Ui.Cover(g, 42, TrackColor));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        if (g.Source != null) text.Children.Add(CardText(g.Source, 11, false));
        text.Children.Add(CardText(g.Name, 13, true));
        row.Children.Add(text);
        var b = Ui.FlatButton(row, g.Name, () =>
        {
            CloseTray();
            Cfg.Played[g.Key] = DateTimeOffset.Now.ToUnixTimeSeconds();
            Save?.Invoke();
            Ui.Open(g.File, g.Args);
        });
        b.Margin = new Thickness(2);
        return b;
    }

    /// <summary>Enfeite do cabeçalho: duas ondas na cor do widget.</summary>
    FrameworkElement Wave()
    {
        var g = new Grid { Height = 30, Width = 130, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        foreach (var (phase, turns, opacity) in new[] { (0.0, 1.5, 0.55), (2.1, 2.0, 0.35) })
        {
            var shape = new StreamGeometry();
            using (var x = shape.Open())
            {
                Point At(double t, double side) => new(130 * t, 15 + Math.Sin(Math.PI * t) * Math.Sin(2 * Math.PI * turns * t + phase) * 13 * side);
                x.BeginFigure(new Point(0, 15), true, true);
                for (var i = 1; i <= 50; i++) x.LineTo(At(i / 50.0, 1), false, true);
                for (var i = 49; i > 0; i--) x.LineTo(At(i / 50.0, -0.25), false, true);
            }
            shape.Freeze();
            g.Children.Add(new System.Windows.Shapes.Path { Data = shape, Fill = Accent, Opacity = opacity });
        }
        return g;
    }
}
