using System.IO;
using ManagedShell.Common.Helpers;

namespace PlasmaBar.Session;

/// <summary>Opens the user's task manager, or the one that comes with Windows.</summary>
public static class TaskManagerApp
{
    /// <summary>File dialog filter for choosing another program.</summary>
    public const string FileFilter = "Programs|*.exe;*.lnk";

    public static void Open(string? path)
    {
        if (path is not null)
        {
            if (File.Exists(path) && ShellHelper.StartProcess(path))
            {
                return;
            }

            FileLogger.Warn($"Could not start the task manager \"{path}\"; opening the Windows one.");
        }

        ShellHelper.StartProcess(Path.Combine(Environment.SystemDirectory, "taskmgr.exe"));
    }
}
