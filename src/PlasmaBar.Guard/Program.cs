using System.Diagnostics;

namespace PlasmaBar.Guard;

/// <summary>
/// Starts PlasmaBar as the shell and keeps the session usable: restarts it after
/// a crash or when it freezes, and starts Explorer when it keeps crashing or the user leaves it.
/// </summary>
internal static class Program
{
    private const int MaxCrashes = 3;
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SessionEndGrace = TimeSpan.FromSeconds(15);

    /// <summary>Test switch: log the Explorer fallback instead of performing it.</summary>
    private const string NoFallbackArgument = "--no-fallback";

    public const string InstallArgument = "--install";
    public const string UninstallArgument = "--uninstall";
    public const string RegisterArgument = "--register-shell";
    public const string UnregisterArgument = "--unregister-shell";
    public const string QuietArgument = "--quiet";

    /// <summary>Does nothing: proves that this program can start.</summary>
    public const string CheckArgument = "--check";

    /// <summary>Followed by PlasmaBar's process id and the taskbar state to restore.</summary>
    private const string WatchArgument = "--watch";

    private static readonly string[] SetupArguments =
        [InstallArgument, UninstallArgument, RegisterArgument, UnregisterArgument];

    private static int Main(string[] args)
    {
        FileLogger.FilePrefix = "plasmabar-guard";
        FileLogger.Initialize();

        if (args.Contains(CheckArgument, StringComparer.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (args is [WatchArgument, var id, var state])
        {
            return TaskbarWatch.Run(int.Parse(id), int.Parse(state));
        }

        if (args.Intersect(SetupArguments, StringComparer.OrdinalIgnoreCase).Any())
        {
            return SetupCommands.Run(args);
        }

        bool allowFallback = !args.Contains(NoFallbackArgument, StringComparer.OrdinalIgnoreCase);
        string[] shellArgs = args
            .Where(a => !a.Equals(NoFallbackArgument, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        string reason;

        try
        {
            using var mutex = new Mutex(true, @"Local\PlasmaBar-Guard-9B3D2C47", out bool isFirst);
            if (!isFirst)
            {
                FileLogger.Warn("Another guard is already running in this session; exiting.");
                return 0;
            }

            string? outcome = Supervise(shellArgs);
            if (outcome is null)
            {
                return 0;
            }

            reason = outcome;
        }
        catch (Exception ex)
        {
            FileLogger.Fatal("The guard itself failed.", ex);
            reason = "the guard failed";
        }

        if (!allowFallback)
        {
            FileLogger.Info($"Would start Explorer because {reason} (disabled by {NoFallbackArgument}).");
            return 0;
        }

        FileLogger.Info($"Starting Explorer because {reason}.");
        return ExplorerFallback.Start() ? 0 : 1;
    }

    /// <summary>Returns why Explorer is needed, or null when nothing more is needed.</summary>
    private static string? Supervise(string[] shellArgs)
    {
        var crashes = new Queue<DateTime>();

        while (true)
        {
            int exitCode = RunShell(shellArgs);
            FileLogger.Info($"PlasmaBar exited with code {exitCode}.");

            switch (exitCode)
            {
                case ShellExitCodes.UserExit:
                    return "the user left PlasmaBar";

                case ShellExitCodes.AlreadyRunning:
                    return null;

                case ShellExitCodes.SessionEnding:
                    // Normally Windows ends this process during the wait. If it
                    // does not, another app cancelled the sign-out.
                    Thread.Sleep(SessionEndGrace);
                    FileLogger.Info("The sign-out did not complete; restarting PlasmaBar.");
                    continue;
            }

            DateTime now = DateTime.UtcNow;
            crashes.Enqueue(now);
            while (now - crashes.Peek() > CrashWindow)
            {
                crashes.Dequeue();
            }

            FileLogger.Warn($"Crash {crashes.Count} of {MaxCrashes} allowed within {CrashWindow.TotalMinutes} minutes.");

            if (crashes.Count >= MaxCrashes)
            {
                return "PlasmaBar keeps crashing";
            }

            Thread.Sleep(TimeSpan.FromSeconds(1));
        }
    }

    private static int RunShell(string[] shellArgs)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "PlasmaBar.exe"))
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };

            start.ArgumentList.Add("--shell");
            foreach (string arg in shellArgs)
            {
                start.ArgumentList.Add(arg);
            }

            using Process process = Process.Start(start)!;
            FileLogger.Info($"Started PlasmaBar (pid {process.Id}).");

            var hang = new HangDetector(process.Id);
            while (!process.WaitForExit(TimeSpan.FromSeconds(3)))
            {
                if (hang.IsHung())
                {
                    FileLogger.Warn("PlasmaBar no longer reacts; ending it.");
                    process.Kill();
                    process.WaitForExit();
                    return ShellExitCodes.Crash;
                }
            }

            return process.ExitCode;
        }
        catch (Exception ex)
        {
            FileLogger.Error("Could not start PlasmaBar.", ex);
            return ShellExitCodes.Crash;
        }
    }
}
