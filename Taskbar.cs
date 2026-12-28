using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace LumeWidget;

/// <summary>Espaço livre à esquerda na barra de tarefas, em pixels da tela.</summary>
public record TaskbarArea(double Left, double Right, double Top, double Height);

/// <summary>
/// Acompanha o espaço entre o botão de clima e o Iniciar. O Windows 11 não tem um jeito oficial de
/// pôr nada ali, então lemos a posição dos botões pela acessibilidade, a cada 2 s, fora da interface.
/// </summary>
public sealed class Taskbar : IDisposable
{
    public event Action<TaskbarArea?>? Updated;
    readonly AutoResetEvent wake = new(false);
    volatile bool enabled, stop;
    AutomationElement? start, weather;
    IntPtr tray;

    public bool Enabled { get => enabled; set { if (enabled == value) return; enabled = value; wake.Set(); } }
    public Taskbar() => new Thread(Loop) { IsBackground = true, Name = "Barra de tarefas" }.Start();
    public void Dispose() { stop = true; wake.Set(); }

    void Loop()
    {
        while (!stop)
        {
            if (enabled)
            {
                TaskbarArea? area = null;
                try { area = Read(); }
                catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException) { start = weather = null; } // o Explorer reiniciou
                if (enabled) Updated?.Invoke(area);
            }
            wake.WaitOne(enabled ? 2000 : -1);
        }
    }

    TaskbarArea? Read()
    {
        var now = Native.FindWindowW("Shell_TrayWnd", null);
        if (now != tray) (tray, start, weather) = (now, null, null);
        if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out var r)) return null;
        if (r.Right - r.Left < r.Bottom - r.Top) return null; // barra na vertical
        var root = AutomationElement.FromHandle(tray);
        start ??= Find(root, "StartButton");
        weather ??= Find(root, "WidgetsButton");
        if (start == null) return null;
        var end = start.Current.BoundingRectangle;
        var begin = weather?.Current.BoundingRectangle ?? Rect.Empty;
        if (end.IsEmpty) { start = null; return null; }
        var left = begin.IsEmpty || begin.Left > end.Left ? r.Left : begin.Right;
        return new TaskbarArea(left, end.Left, r.Top, r.Bottom - r.Top);
    }

    static AutomationElement? Find(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
}
