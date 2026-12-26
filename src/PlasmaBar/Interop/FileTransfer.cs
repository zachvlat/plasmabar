using System.Runtime.InteropServices;

namespace PlasmaBar.Interop;

/// <summary>
/// Copies, moves and deletes files through the Windows shell, which supplies the
/// progress, conflict and confirmation dialogs.
/// </summary>
internal static class FileTransfer
{
    private const uint FoMove = 1;
    private const uint FoCopy = 2;
    private const uint FoDelete = 3;

    private const ushort FofRenameOnCollision = 0x0008;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofWantNukeWarning = 0x4000;

    public static void CopyOrMove(IReadOnlyCollection<string> paths, string directory, bool move)
    {
        // Moving into the folder a file is already in does nothing; copying there
        // makes a "- Copy", as Explorer does.
        var elsewhere = paths.Where(p => !IsIn(p, directory)).ToArray();
        var alreadyThere = paths.Where(p => IsIn(p, directory)).ToArray();

        if (elsewhere.Length > 0)
        {
            Run(move ? FoMove : FoCopy, elsewhere, directory, FofAllowUndo);
        }

        if (alreadyThere.Length > 0 && !move)
        {
            Run(FoCopy, alreadyThere, directory, FofAllowUndo | FofRenameOnCollision);
        }
    }

    /// <summary>
    /// Sends files to the Recycle Bin, or deletes them for good. Windows asks first
    /// when a file is too large for the bin, and always before a permanent delete.
    /// </summary>
    public static void Delete(IReadOnlyCollection<string> paths, bool permanently)
    {
        if (paths.Count > 0)
        {
            Run(FoDelete, paths, null, permanently ? (ushort)0 : (ushort)(FofAllowUndo | FofWantNukeWarning));
        }
    }

    private static bool IsIn(string path, string directory) => string.Equals(
        System.IO.Path.GetDirectoryName(path),
        System.IO.Path.TrimEndingDirectorySeparator(directory),
        StringComparison.OrdinalIgnoreCase);

    private static void Run(uint operation, IReadOnlyCollection<string> paths, string? target, int flags)
    {
        var data = new ShFileOpStruct
        {
            Function = operation,
            // The lists end with an extra null; the marshaller adds the final one.
            From = string.Join('\0', paths) + '\0',
            To = target is null ? null : target + '\0',
            Flags = (ushort)flags
        };

        // A foreground thread: exiting PlasmaBar must not cut a transfer short.
        var thread = new Thread(() =>
        {
            int result = SHFileOperation(ref data);
            FileLogger.Info($"File operation {operation} on {paths.Count} item(s): result {result}, aborted={data.Aborted}.");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct operation);
}
