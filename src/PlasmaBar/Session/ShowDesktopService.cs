using ManagedShell.Interop;
using ManagedShell.WindowsTasks;

namespace PlasmaBar.Session;

/// <summary>Minimizes every window, and brings the same windows back the next time.</summary>
public sealed class ShowDesktopService(Tasks tasks)
{
    private List<ApplicationWindow> _minimized = new();

    public void Toggle()
    {
        var windows = tasks.GroupedWindows.Cast<object>()
            .OfType<ApplicationWindow>()
            .Where(w => w.ShowInTaskbar)
            .ToList();
        var open = windows.Where(w => !NativeMethods.IsIconic(w.Handle) && w.CanMinimize).ToList();

        if (open.Count > 0)
        {
            open.ForEach(w => w.Minimize());
            _minimized = open;
            return;
        }

        foreach (ApplicationWindow window in _minimized.Where(windows.Contains))
        {
            if (NativeMethods.IsIconic(window.Handle))
            {
                window.Restore();
            }
        }

        _minimized.Clear();
    }
}
