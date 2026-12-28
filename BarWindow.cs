using System.Windows.Input;
using System.Windows.Interop;

namespace LumeWidget;

public sealed class BarWindow : Window
{
    readonly Config cfg;
    readonly Sensors sensors;
    readonly StackPanel panel = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 12) };
    readonly ScaleTransform scale = new(1, 1);
    readonly List<Widget> widgets = new();
    readonly Native.WinEventProc onForeground;
    IntPtr hwnd, hook;
    Snapshot last = new();
    int level = -1;

    FrameworkElement? dragItem;
    Panel dragHost = null!;
    WidgetConfig? dragWidget; // preenchido só ao arrastar um atalho
    Point dragStart;
    bool dragging;

    /// <summary>Abrir o menu, na página pedida (null = a última).</summary>
    public event Action<string?>? OpenSettings;
    /// <summary>A própria barra mudou a configuração (arrastar widget ou soltar atalho).</summary>
    public event Action? ConfigEdited;
    /// <summary>Só gravar: nada muda na aparência da barra.</summary>
    public event Action? ConfigTouched;

    public BarWindow(Config cfg, Sensors sensors)
    {
        (this.cfg, this.sensors) = (cfg, sensors);
        Title = "Lume Widget";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        panel.LayoutTransform = scale;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Content = panel;

        onForeground = (_, _, _, _, _, _, _) => UpdateLevel();
        SizeChanged += (_, _) =>
        {
            Place();
            if (docked && !dragging && ActualWidth > Available + 1) Dispatcher.BeginInvoke(Rebuild); // um texto cresceu
        };
        if (cfg.Taskbar)
        {
            // Espera a primeira medida da barra de tarefas para não piscar no topo da tela
            Opacity = 0;
            var late = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            late.Tick += (_, _) => { late.Stop(); Opacity = 1; };
            late.Start();
        }
        Closed += (_, _) =>
        {
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
            foreach (var w in widgets) w.Detach();
            widgets.Clear();
            hwnd = IntPtr.Zero;
        };
        MouseRightButtonUp += (_, _) => OpenSettings?.Invoke(null);
        PreviewMouseLeftButtonDown += DragBegin;
        PreviewMouseMove += DragMove_;
        PreviewMouseLeftButtonUp += (_, e) => { if (dragging) e.Handled = true; DragEnd(); };
        LostMouseCapture += (_, e) => { if (e.OriginalSource == panel) DragEnd(); };
        Rebuild();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        // Não rouba o foco nem aparece no Alt+Tab
        Native.SetWindowLongPtr(hwnd, -20, Native.GetWindowLongPtr(hwnd, -20) | 0x08000000 | 0x80);
        HwndSource.FromHwnd(hwnd)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != 0x21) return IntPtr.Zero; // WM_MOUSEACTIVATE: clicar na barra não tira o foco do programa em uso
            handled = true;
            return new IntPtr(3);
        });
        hook = Native.SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0);
        UpdateLevel();
    }

    // ---- Posição: topo da tela ou espaço livre da barra de tarefas ----
    TaskbarArea? area;
    bool docked;
    double fitted; // largura disponível na última vez que ajustamos o tamanho

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    double Available => area == null ? 0 : (area.Right - area.Left) / Dpi - 8;

    /// <summary>Null = não achamos espaço na barra de tarefas; a barra volta para o topo da tela.</summary>
    public void SetArea(TaskbarArea? a)
    {
        area = a;
        Opacity = 1;
        if (dragging) return;
        var dock = ShouldDock;
        // Reajusta se não cabe mais ou se abriu um espaço que vale a pena
        if (dock != docked || (docked && (ActualWidth > Available + 1 || Available > fitted + 60))) Rebuild();
        Place();
        UpdateLevel();
    }

    bool ShouldDock => hwnd != IntPtr.Zero && cfg.Taskbar && Available >= 150;

    /// <summary>
    /// Vira filha da barra de tarefas. Só ficar por cima não basta: com o Iniciar ou a pesquisa abertos, o Windows
    /// leva a barra de tarefas para uma camada acima de todas as janelas comuns.
    /// </summary>
    void Embed()
    {
        var tray = Native.FindWindowW("Shell_TrayWnd", null);
        if (hwnd == IntPtr.Zero || tray == IntPtr.Zero) return;
        var style = Native.GetWindowLongPtr(hwnd, -16).ToInt64();
        Native.SetWindowLongPtr(hwnd, -16, new IntPtr((style & ~0x80000000L) | 0x40000000L)); // WS_POPUP -> WS_CHILD
        Native.SetParent(hwnd, tray);
    }

    public void Place()
    {
        if (docked && area != null)
        {
            // Posição relativa à barra de tarefas, em pixels inteiros para não embaçar
            Native.GetWindowRect(Native.GetParent(hwnd), out var tray);
            var height = ActualHeight * Dpi;
            Native.SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(area.Left + 4 - tray.Left), (int)Math.Round((area.Height - height) / 2), 0, 0, 0x1 | 0x10);
            return;
        }
        Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
        Top = SystemParameters.WorkArea.Top;
    }

    public void Rebuild()
    {
        if (docked && !ShouldDock) { Close(); return; } // o Program abre outra, já fora da barra de tarefas
        if (!docked && ShouldDock) Embed();
        docked = ShouldDock;
        if (!docked)
        {
            panel.Margin = new Thickness(10, 8, 10, 12);
            scale.ScaleX = scale.ScaleY = cfg.Scale;
            Fill(0);
        }
        else
        {
            fitted = Available;
            panel.Margin = new Thickness(4);
            var size = Math.Min(cfg.Scale, area!.Height / Dpi / 46); // cápsula de 38 + margens
            scale.ScaleX = scale.ScaleY = size;
            var room = fitted - 14; // folga para quando algum número passar a ter 3 dígitos (100%)
            // Encurta por etapas até caber; depois diminui; por último esconde os do fim
            for (var compact = 0; compact <= 3; compact++)
            {
                Fill(compact);
                if (Wanted() <= room) break;
            }
            if (Wanted() > room) scale.ScaleX = scale.ScaleY = Math.Max(0.75 * size, size * room / Wanted() * 0.995);
            foreach (var pill in Items(panel).AsEnumerable().Reverse())
            {
                if (Wanted() <= room) break;
                pill.Visibility = Visibility.Collapsed;
            }
            var extra = (room - Wanted()) / scale.ScaleX - 4;
            foreach (var w in widgets) if (extra > 0) extra -= w.Grow(extra);
        }
        foreach (var w in widgets) w.Settle();
        // Texto alinhado aos pixels no tamanho original; em outros tamanhos esse modo deforma as letras
        TextOptions.SetTextFormattingMode(panel, Math.Abs(scale.ScaleX - 1) < 0.001 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        UpdateLevel();
    }

    double Wanted()
    {
        panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return panel.DesiredSize.Width;
    }

    void Fill(int compact)
    {
        var theme = Theme.Get(cfg.Theme);
        panel.Children.Clear();
        foreach (var old in widgets) old.Detach();
        widgets.Clear();
        foreach (var w in cfg.Widgets.Where(w => !w.Off))
        {
            if (WidgetCatalog.Find(w.Type)!.HasDrive) sensors.WatchDrive(w.Drive);
            var widget = Widget.Create(w, theme, compact, docked);
            widgets.Add(widget);
            var pill = theme.Pill(widget.View, cfg.Opacity, theme.AccentFor(w));
            pill.Tag = w;
            if (widget.Empty) pill.Visibility = Visibility.Collapsed;
            widget.Refit = () => Dispatcher.BeginInvoke(() => { if (hwnd != IntPtr.Zero && !dragging) Rebuild(); });
            widget.OpenSettings = page => OpenSettings?.Invoke(page);
            widget.Save = () => ConfigTouched?.Invoke();
            widget.Attach(pill);
            if (w.Type is "atalhos" or "jogos") AcceptDrops(pill, w);
            panel.Children.Add(pill);
        }
        if (!docked || widgets.Count == 0) // na barra de tarefas o espaço vai para os widgets; configura-se com o botão direito
        {
            var plus = new TextBlock { Text = "+", FontSize = 17, Foreground = Ui.Brush(theme.Text), Width = 18, TextAlignment = TextAlignment.Center };
            var open = Ui.FlatButton(plus, "Adicionar ou configurar widgets", () => OpenSettings?.Invoke("paineis"));
            panel.Children.Add(theme.Pill(open, cfg.Opacity, theme.Accent ?? "#4FA3FF"));
        }
        if (cfg.Updates && Updates.Found is { } release)
        {
            var color = theme.Accent ?? "#6FE3A5";
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(new TextBlock { Text = "\uE896", FontFamily = Ui.Symbols, FontSize = 14, Foreground = Ui.Brush(color), Width = 20, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (compact == 0) p.Children.Add(new TextBlock { Text = "Atualizar", Foreground = Ui.Brush(theme.Text), FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(theme.Pill(Ui.FlatButton(p, $"Lume Widget {release.Version} disponível", () => OpenSettings?.Invoke(null)), cfg.Opacity, color));
        }
        if (compact > 0)
            foreach (Pill pill in panel.Children)
                (pill.Margin, pill.Inset) = (new Thickness(2, 0, 2, 0), 6);
        foreach (var w in widgets) w.Tick(last);
    }

    public Snapshot Last => last;

    public void Update(Snapshot s)
    {
        last = s;
        foreach (var w in widgets) w.Tick(s);
        UpdateLevel();
    }

    /// <summary>
    /// Normal: atrás das janelas, mas visível na área de trabalho (inclusive com Win+D).
    /// "Sempre visível": por cima de tudo, menos de jogos e vídeos em tela cheia.
    /// </summary>
    void UpdateLevel()
    {
        if (hwnd == IntPtr.Zero) return;
        if (docked)
        {
            Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // na frente dos botões; tela cheia é com a barra de tarefas
            return;
        }
        var fg = Native.GetForegroundWindow();
        var desktop = Native.ClassName(fg) is "WorkerW" or "Progman";
        var top = desktop || (cfg.Topmost && !Native.IsFullscreen(fg, hwnd)) ? 1 : 0;
        if (top == level) return;
        level = top;
        const uint flags = 0x1 | 0x2 | 0x10; // sem mover, redimensionar ou ativar
        Native.SetWindowPos(hwnd, top == 1 ? -1 : -2, 0, 0, 0, 0, flags);
        if (top == 0) Native.SetWindowPos(hwnd, 1, 0, 0, 0, 0, flags);
    }

    void AcceptDrops(Pill pill, WidgetConfig w)
    {
        pill.AllowDrop = true;
        pill.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        pill.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            w.Shortcuts.AddRange(files.Where(f => !w.Shortcuts.Contains(f)));
            ConfigEdited?.Invoke();
        };
    }

    // Arrastar um atalho muda a ordem dos atalhos; arrastar o resto da cápsula muda a ordem dos widgets
    static List<FrameworkElement> Items(Panel host) => host.Children.OfType<FrameworkElement>().Where(c => c.Tag != null).ToList();

    void DragBegin(object sender, MouseButtonEventArgs e)
    {
        dragItem = null;
        if (Items(panel).FirstOrDefault(p => p.IsMouseOver) is not Pill { Tag: WidgetConfig w } pill) return;
        (dragItem, dragHost, dragWidget) = (pill, panel, null);
        if (w.Type == "atalhos" && w.Shortcuts.Count > 1 && pill.Content is Panel icons && Items(icons).FirstOrDefault(b => b.IsMouseOver) is { } icon)
            (dragItem, dragHost, dragWidget) = (icon, icons, w);
        dragStart = e.GetPosition(dragHost);
    }

    void DragMove_(object sender, MouseEventArgs e)
    {
        if (dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
        var x = e.GetPosition(dragHost).X;
        if (!dragging)
        {
            if (Math.Abs(x - dragStart.X) < 8) return;
            dragging = true;
            panel.CaptureMouse(); // cancela o clique no atalho
            dragItem.Opacity = 0.6;
        }
        var items = Items(dragHost);
        var from = items.IndexOf(dragItem);
        var to = items.Count(p => p != dragItem && p.TranslatePoint(new Point(p.ActualWidth / 2, 0), dragHost).X < x);
        if (to == from) return;
        if (dragWidget != null) MoveItem(dragWidget.Shortcuts, from, to);
        else
        {
            var shown = cfg.Widgets.Where(w => !w.Off).ToList();
            MoveItem(shown, from, to);
            cfg.SetOrder(shown);
        }
        dragHost.Children.Remove(dragItem);
        dragHost.Children.Insert(to, dragItem);
        dragHost.UpdateLayout();
    }

    static void MoveItem<T>(List<T> list, int from, int to)
    {
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }

    void DragEnd()
    {
        var moved = dragging;
        dragging = false;
        dragItem = null;
        if (!moved) return;
        if (panel.IsMouseCaptured) panel.ReleaseMouseCapture();
        ConfigEdited?.Invoke();
    }
}
