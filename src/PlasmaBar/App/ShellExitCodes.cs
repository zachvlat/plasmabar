namespace PlasmaBar;

/// <summary>
/// Exit-code contract between PlasmaBar.exe and PlasmaBar.Guard.exe. This file is
/// compiled into both. Any code not listed here counts as a crash.
/// </summary>
internal static class ShellExitCodes
{
    /// <summary>The user chose to leave PlasmaBar: hand the session to Explorer.</summary>
    public const int UserExit = 0;

    public const int Crash = 1;

    /// <summary>Another PlasmaBar already runs in this session: nothing to guard.</summary>
    public const int AlreadyRunning = 10;

    /// <summary>Windows is signing out or shutting down.</summary>
    public const int SessionEnding = 11;
}
