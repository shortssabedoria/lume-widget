using System.Globalization;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;
using F = System.Windows.Forms;

namespace LumeWidget;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var updated = args is ["--atualizado"]; // aberto pelo instalador, depois de uma atualização
#if TESTE
        if (Environment.GetEnvironmentVariable("LUME_TESTE_CONFIG") is { } forced) args = ["--config", forced];
#endif
        // --config <arquivo>: usa outra configuração (serve para testes)
        var id = "LumeWidget";
        if (args is ["--config", var file]) { Config.FilePath = Path.GetFullPath(file); id += ".teste"; }
        else MigrateOldName();

        // Abrir de novo só mostra as configurações da barra que já está rodando
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, id, out var first);
        if (!first) { signal.Set(); return; }

        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var cfg = Config.Load();
        using var sensors = new Sensors();
        using var taskbar = new Taskbar();
        BarWindow bar = null!;
        TaskbarArea? area = null;
        var visible = true;
        var exiting = false;
        SettingsWindow? settings = null;

        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        void Save()
        {
            save.Stop();
            try { cfg.Save(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { MessageBox.Show("Não consegui salvar a configuração:\n" + e.Message, "Lume Widget"); }
        }
        save.Tick += (_, _) => Save();
        void Redraw() { taskbar.Enabled = cfg.Taskbar; bar.Rebuild(); bar.Place(); }
        void SaveSoon() { save.Stop(); save.Start(); }
        void Configure(string? page)
        {
            if (settings == null)
            {
                settings = new SettingsWindow(cfg, bar.Last, Redraw, SaveSoon);
                settings.Closed += (_, _) => settings = null;
                settings.Show();
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            if (page != null) settings.Go(page);
            settings.Activate();
        }
        void OpenBar()
        {
            bar = new BarWindow(cfg, sensors);
            bar.OpenSettings += Configure;
            bar.ConfigEdited += () => { Redraw(); SaveSoon(); settings?.Reload(); };
            bar.ConfigTouched += () => { SaveSoon(); settings?.Reload(); };
            // A janela fecha ao sair da barra de tarefas, ou se o Explorer reiniciar: abre outra no lugar
            bar.Closed += (_, _) => { if (!exiting) app.Dispatcher.BeginInvoke(OpenBar); };
            if (!visible) return;
            bar.Show();
            if (area != null) bar.SetArea(area);
        }

        using var tray = new F.NotifyIcon { Text = "Lume Widget", Icon = TrayIcon(), Visible = true, ContextMenuStrip = new F.ContextMenuStrip() };
        tray.ContextMenuStrip.Items.Add("Configurar", null, (_, _) => Configure(null));
        tray.ContextMenuStrip.Items.Add("Mostrar/ocultar barra", null, (_, _) => { visible = !visible; if (visible) bar.Show(); else bar.Hide(); });
        tray.ContextMenuStrip.Items.Add("Sair", null, (_, _) => { exiting = true; app.Shutdown(); });
        tray.DoubleClick += (_, _) => Configure(null);

        // Atualizações: cápsula na barra, aviso no menu e uma notificação por versão
        Release? shown = null;
        Updates.Changed += () =>
        {
            settings?.ShowUpdate();
            if (Updates.Found == shown) return;
            shown = Updates.Found;
            bar.Rebuild();
            if (shown == null || cfg.Announced == shown.Version.ToString()) return;
            cfg.Announced = shown.Version.ToString();
            SaveSoon();
            tray.ShowBalloonTip(8000, $"Lume Widget {shown.Version} disponível", "Clique para ver e atualizar.", F.ToolTipIcon.None);
        };
        Updates.Leaving += going => { if (going && save.IsEnabled) Save(); tray.Visible = !going; }; // o instalador fecha à força: sem isto o ícone ficaria perdido
        tray.BalloonTipClicked += (_, _) => Configure(null);

        var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => app.Dispatcher.BeginInvoke(() => Configure(null)), null, -1, false);
        EventHandler display = (_, _) => app.Dispatcher.BeginInvoke(() => bar.Place());
        SystemEvents.DisplaySettingsChanged += display;

        sensors.Updated += s => app.Dispatcher.BeginInvoke(() => { bar.Update(s); settings?.Tick(s); });
        taskbar.Updated += a => app.Dispatcher.BeginInvoke(() => { area = a; bar.SetArea(a); });
        taskbar.Enabled = cfg.Taskbar; // só depois de ligar o evento, para não perder a primeira medida
        OpenBar();
        sensors.Start();
        if (updated) tray.ShowBalloonTip(5000, "Lume Widget atualizado", $"Agora você tem a versão {Updates.Current}.", F.ToolTipIcon.None);
        Updates.Watch(() => cfg.Updates);
        app.Run();

        SystemEvents.DisplaySettingsChanged -= display;
        wait.Unregister(null);
        if (save.IsEnabled) Save();
    }

    /// <summary>O programa se chamava "Barra de Widgets": traz a configuração e o início automático de lá.</summary>
    static void MigrateOldName()
    {
        try
        {
            var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".barra-widgets", "config.json");
            if (!File.Exists(Config.FilePath) && File.Exists(old))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Config.FilePath)!);
                File.Copy(old, Config.FilePath);
            }
            Autostart.MigrateOldName();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.WriteLine(e); }
    }

    static D.Icon TrayIcon()
    {
        using var ico = Application.GetResourceStream(new Uri("pack://application:,,,/lume.ico")).Stream;
        return new D.Icon(ico, F.SystemInformation.SmallIconSize);
    }
}
