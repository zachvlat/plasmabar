using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace PlasmaBar.Guard;

/// <summary>A problem whose message is meant for the user.</summary>
internal sealed class InstallException(string message) : Exception(message);

/// <summary>
/// Installs PlasmaBar for the current user, without administrator rights. The
/// folders and registry root are parameters so tests do not touch the real ones.
/// </summary>
internal sealed class Installer(string directory, string shortcutFolder, RegistryKey root)
{
    private const string ShellFile = "PlasmaBar.exe";
    private const string GuardFile = "PlasmaBar.Guard.exe";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppsListKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PlasmaBar";

    private readonly string _shortcut = Path.Combine(shortcutFolder, "PlasmaBar.lnk");

    public static Installer ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PlasmaBar"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Registry.CurrentUser);

    public ShellRegistration Shell { get; } = new(root);

    public string GuardPath => Path.Combine(directory, GuardFile);

    public string ShellPath => Path.Combine(directory, ShellFile);

    /// <summary>Copies the programs and adds PlasmaBar to the Apps list. Also updates.</summary>
    public void Install(string sourceDirectory)
    {
        ThrowIfRunning();

        if (!SamePath(sourceDirectory, directory))
        {
            foreach (string file in new[] { ShellFile, GuardFile })
            {
                if (!File.Exists(Path.Combine(sourceDirectory, file)))
                {
                    throw new InstallException($"{file} is missing. Keep both programs in the same folder.");
                }

                // Development builds need dozens of other files next to them.
                if (File.Exists(Path.Combine(sourceDirectory, Path.ChangeExtension(file, ".dll"))))
                {
                    throw new InstallException("This is a development build. Run publish.ps1 and install from dist\\win-x64.");
                }
            }

            // Copy everything before replacing anything, so that a full disk
            // cannot leave half an update behind.
            Directory.CreateDirectory(directory);
            foreach (string file in new[] { ShellFile, GuardFile })
            {
                File.Copy(Path.Combine(sourceDirectory, file), Path.Combine(directory, file + ".new"), overwrite: true);
            }

            foreach (string file in new[] { ShellFile, GuardFile })
            {
                File.Move(Path.Combine(directory, file + ".new"), Path.Combine(directory, file), overwrite: true);
            }
        }

        AddToAppsList();
        CreateShortcut();
        FileLogger.Info($"Installed to {directory}.");
    }

    /// <summary>Makes the installed copy the shell, after checking that it starts.</summary>
    public void RegisterShell()
    {
        if (!File.Exists(GuardPath) || !File.Exists(ShellPath))
        {
            throw new InstallException("Install PlasmaBar first.");
        }

        using Process check = Process.Start(new ProcessStartInfo(GuardPath, Program.CheckArgument) { UseShellExecute = false })!;
        if (!check.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            check.Kill();
            throw new InstallException("The installed guard does not respond, so it was not registered as the shell.");
        }

        if (check.ExitCode != 0)
        {
            throw new InstallException("The installed guard does not start, so it was not registered as the shell.");
        }

        Shell.Register(GuardPath);
    }

    /// <summary>Removes everything Install added. Settings and logs are kept.</summary>
    public RestoreResult Uninstall()
    {
        ThrowIfRunning();

        // The shell goes first: a later failure must not leave it pointing at
        // deleted files.
        RestoreResult result = Shell.Restore(GuardPath);

        using (RegistryKey? run = root.OpenSubKey(RunKey, writable: true))
        {
            // Set by "Start with Windows" in PlasmaBar's settings.
            if (run?.GetValue("PlasmaBar") is string command &&
                command.Contains(ShellPath, StringComparison.OrdinalIgnoreCase))
            {
                run.DeleteValue("PlasmaBar");
            }
        }

        RestoreWindowsColors();
        File.Delete(_shortcut);
        root.DeleteSubKey(AppsListKey, throwOnMissingSubKey: false);

        if (Directory.Exists(directory))
        {
            File.Delete(ShellPath);
            if (SamePath(Environment.ProcessPath, GuardPath))
            {
                DeleteAfterExit();
            }
            else
            {
                File.Delete(GuardPath);
                DeleteIfEmpty();
            }
        }

        FileLogger.Info("Uninstalled.");
        return result;
    }

    /// <summary>PlasmaBar can change these, and they would outlive it.</summary>
    private static void RestoreWindowsColors()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile))
            {
                return;
            }

            // The settings stay as they are, so a new install applies its colours again.
            using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(AppPaths.SettingsFile));
            if (settings.RootElement.TryGetProperty("OriginalWindowsColors", out JsonElement colors) &&
                colors.ValueKind == JsonValueKind.Object)
            {
                WindowsColors.Write(colors.Deserialize<Dictionary<string, string>>()!);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not restore Windows' selection colours.", ex);
        }
    }

    private void ThrowIfRunning()
    {
        foreach (string name in new[] { "PlasmaBar", "PlasmaBar.Guard" })
        {
            foreach (Process process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.Id != Environment.ProcessId && SamePath(GetPath(process), Path.Combine(directory, name + ".exe")))
                    {
                        throw new InstallException(
                            "PlasmaBar is running. Right-click its panel, choose \"Exit PlasmaBar\", then try again.");
                    }
                }
            }
        }
    }

    private static string? GetPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Another user's process, or one that just ended.
            return null;
        }
    }

    private void AddToAppsList()
    {
        using RegistryKey key = root.CreateSubKey(AppsListKey);
        key.SetValue("DisplayName", "PlasmaBar");
        key.SetValue("DisplayVersion", typeof(Installer).Assembly.GetName().Version!.ToString(3));
        key.SetValue("DisplayIcon", ShellPath);
        key.SetValue("InstallLocation", directory);
        key.SetValue("UninstallString", $"\"{GuardPath}\" {Program.UninstallArgument}");
        key.SetValue("QuietUninstallString", $"\"{GuardPath}\" {Program.UninstallArgument} {Program.QuietArgument}");
        key.SetValue("EstimatedSize", (int)((new FileInfo(ShellPath).Length + new FileInfo(GuardPath).Length) / 1024));
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    private void CreateShortcut()
    {
        try
        {
            Directory.CreateDirectory(shortcutFolder);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
            dynamic shortcut = shell.CreateShortcut(_shortcut);
            shortcut.TargetPath = ShellPath;
            shortcut.WorkingDirectory = directory;
            shortcut.Save();
        }
        catch (Exception ex)
        {
            // PlasmaBar works without it.
            FileLogger.Warn("Could not create the Start menu shortcut.", ex);
        }
    }

    /// <summary>A running program cannot delete itself, so cmd does it a moment later.</summary>
    private void DeleteAfterExit()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
            Arguments = "/d /c \"for /l %i in (1,1,30) do @if exist \"%PB_FILE%\" (ping -n 2 127.0.0.1 >nul & del /q \"%PB_FILE%\") " +
                        "& rmdir \"%PB_DIR%\"\""
        };

        // Variables, because a path inside the command could contain special characters.
        start.Environment["PB_FILE"] = GuardPath;
        start.Environment["PB_DIR"] = directory;
        Process.Start(start)?.Dispose();
    }

    /// <summary>Never deletes files that Install did not put there.</summary>
    private void DeleteIfEmpty()
    {
        if (!Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null &&
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
