using Microsoft.Win32;

namespace PlasmaBar.Guard;

internal enum RestoreResult
{
    /// <summary>PlasmaBar was not the registered shell, so nothing was changed.</summary>
    NotRegistered,

    PreviousShell,

    /// <summary>There was no previous shell, or its program no longer exists.</summary>
    WindowsDefault
}

/// <summary>
/// Makes the guard the current user's Windows shell and undoes it again. The
/// machine-wide setting (normally Explorer) is never touched.
/// </summary>
internal sealed class ShellRegistration(RegistryKey root)
{
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string PolicyKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string BackupKey = @"Software\PlasmaBar\PreviousShell";
    private const string ShellValue = "Shell";

    public bool IsRegistered(string guardPath) =>
        string.Equals(GetProgram(Current()), guardPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes effect at the next sign-in.</summary>
    public void Register(string guardPath)
    {
        using (RegistryKey? policy = root.OpenSubKey(PolicyKey))
        {
            if (policy?.GetValue(ShellValue) is not null)
            {
                throw new InstallException("A Windows policy sets the shell for this account, so PlasmaBar cannot be registered.");
            }
        }

        // Registering twice must not replace the backup with PlasmaBar itself.
        if (IsRegistered(guardPath))
        {
            return;
        }

        using RegistryKey winlogon = root.CreateSubKey(WinlogonKey);
        object? previous = winlogon.GetValue(ShellValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

        // The backup must be complete before the shell changes.
        root.DeleteSubKey(BackupKey, throwOnMissingSubKey: false);
        using (RegistryKey backup = root.CreateSubKey(BackupKey))
        {
            if (previous is not null)
            {
                backup.SetValue(ShellValue, previous, winlogon.GetValueKind(ShellValue));
            }

            backup.Flush();
        }

        winlogon.SetValue(ShellValue, $"\"{guardPath}\"", RegistryValueKind.String);
        winlogon.Flush();
        FileLogger.Info($"Registered as the shell. Previous value: {previous ?? "none"}.");
    }

    /// <summary>Puts the previous shell back. Takes effect at the next sign-in.</summary>
    public RestoreResult Restore(string guardPath)
    {
        // Someone may have chosen another shell since; that choice wins.
        if (!IsRegistered(guardPath))
        {
            root.DeleteSubKey(BackupKey, throwOnMissingSubKey: false);
            FileLogger.Info("PlasmaBar is not the registered shell; leaving the registration alone.");
            return RestoreResult.NotRegistered;
        }

        using RegistryKey winlogon = root.CreateSubKey(WinlogonKey);
        RestoreResult result;

        using (RegistryKey? backup = root.OpenSubKey(BackupKey))
        {
            object? previous = backup?.GetValue(ShellValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

            if (previous is not null && ProgramExists(previous as string))
            {
                winlogon.SetValue(ShellValue, previous, backup!.GetValueKind(ShellValue));
                FileLogger.Info($"Put back the previous shell: {previous}.");
                result = RestoreResult.PreviousShell;
            }
            else
            {
                // Without a user value, Windows uses the machine's: Explorer.
                winlogon.DeleteValue(ShellValue, throwOnMissingValue: false);
                FileLogger.Info($"Back to the Windows default shell. Previous value: {previous ?? "none"}.");
                result = RestoreResult.WindowsDefault;
            }
        }

        winlogon.Flush();
        root.DeleteSubKey(BackupKey, throwOnMissingSubKey: false);
        return result;
    }

    private string? Current()
    {
        using RegistryKey? winlogon = root.OpenSubKey(WinlogonKey);
        return winlogon?.GetValue(ShellValue) as string;
    }

    /// <summary>A missing program would leave the user with a black screen at sign-in.</summary>
    private static bool ProgramExists(string? command)
    {
        string? program = GetProgram(command);
        return !string.IsNullOrWhiteSpace(program) &&
               (!Path.IsPathRooted(program) || File.Exists(program));
    }

    /// <summary>The program part of a command line such as <c>"C:\a b\shell.exe" -x</c>.</summary>
    private static string? GetProgram(string? command)
    {
        if (command is null)
        {
            return null;
        }

        command = Environment.ExpandEnvironmentVariables(command).Trim();
        if (command.StartsWith('"'))
        {
            int quote = command.IndexOf('"', 1);
            return quote < 0 ? command[1..] : command[1..quote];
        }

        int end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? command : command[..(end + 4)];
    }
}
