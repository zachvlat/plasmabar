using System.Runtime.InteropServices;

namespace PlasmaBar.Guard;

/// <summary>Runs the install commands and talks to the user about them.</summary>
internal static class SetupCommands
{
    private const uint IconError = 0x10;
    private const uint IconQuestion = 0x20;
    private const uint IconInformation = 0x40;
    private const uint YesNo = 0x4;
    private const uint DefaultNo = 0x100;
    private const uint Foreground = 0x10000;
    private const int Yes = 6;

    public static int Run(string[] args)
    {
        bool Has(string argument) => args.Contains(argument, StringComparer.OrdinalIgnoreCase);
        bool quiet = Has(Program.QuietArgument);

        try
        {
            Installer installer = Installer.ForCurrentUser();

            if (Has(Program.UninstallArgument))
            {
                if (quiet || Ask("Uninstall PlasmaBar?\n\nYour settings are kept."))
                {
                    RestoreResult result = installer.Uninstall();
                    Tell(quiet, "PlasmaBar is uninstalled." + Describe(result));
                }

                return 0;
            }

            if (Has(Program.UnregisterArgument))
            {
                RestoreResult result = installer.Shell.Restore(installer.GuardPath);
                Tell(quiet, result == RestoreResult.NotRegistered
                    ? "PlasmaBar is not your Windows shell. Nothing was changed."
                    : "PlasmaBar is no longer your Windows shell." + Describe(result));
                return 0;
            }

            if (Has(Program.InstallArgument))
            {
                installer.Install(AppContext.BaseDirectory);
            }

            bool register = Has(Program.RegisterArgument);
            if (!register && !quiet && !installer.Shell.IsRegistered(installer.GuardPath))
            {
                register = Ask(
                    "PlasmaBar is installed.\n\n" +
                    "Do you also want it to replace the Windows desktop and taskbar from your next sign-in? " +
                    "This affects only your account, and uninstalling puts your current shell back.\n\n" +
                    "Choose No to only start it from the Start menu.");
            }

            if (register)
            {
                installer.RegisterShell();
                Tell(quiet, "PlasmaBar is your Windows shell from the next sign-in.\n\n" +
                            "If you ever get stuck: press Ctrl+Shift+Esc, choose Run new task, and enter\n" +
                            $"\"{installer.GuardPath}\" {Program.UnregisterArgument}");
            }

            return 0;
        }
        catch (Exception ex)
        {
            FileLogger.Error("Setup failed.", ex);
            if (quiet)
            {
                // Shown by the setup program.
                Console.Error.WriteLine(ex.Message);
            }
            else
            {
                _ = MessageBox(IntPtr.Zero, ex.Message, "PlasmaBar", IconError | Foreground);
            }

            return 1;
        }
    }

    private static string Describe(RestoreResult result) => result switch
    {
        RestoreResult.PreviousShell => "\n\nYour previous shell is back from the next sign-in.",
        RestoreResult.WindowsDefault => "\n\nThe normal Windows desktop is back from the next sign-in.",
        _ => string.Empty
    };

    private static bool Ask(string text) =>
        MessageBox(IntPtr.Zero, text, "PlasmaBar", YesNo | DefaultNo | IconQuestion | Foreground) == Yes;

    private static void Tell(bool quiet, string text)
    {
        if (!quiet)
        {
            _ = MessageBox(IntPtr.Zero, text, "PlasmaBar", IconInformation | Foreground);
        }
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}
