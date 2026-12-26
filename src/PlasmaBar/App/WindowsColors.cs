using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlasmaBar;

/// <summary>
/// Reads and changes the current user's Windows highlight colours, as texts like
/// "255 199 144". Also compiled into the guard, which restores them on uninstall.
/// </summary>
internal static class WindowsColors
{
    private const string KeyPath = @"Control Panel\Colors";

    // Registry names with the matching numbers for SetSysColors.
    private static readonly (string Name, int Index)[] Entries =
        [("Hilight", 13), ("HilightText", 14), ("HotTrackingColor", 26)];

    public static Dictionary<string, string> Read()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return Entries.ToDictionary(e => e.Name, e =>
        {
            int live = GetSysColor(e.Index);
            return key?.GetValue(e.Name) as string ?? $"{live & 255} {(live >> 8) & 255} {(live >> 16) & 255}";
        });
    }

    public static void Write(IReadOnlyDictionary<string, string> colors)
    {
        Dictionary<string, string> current = Read();
        var changes = Entries.Where(e => colors.TryGetValue(e.Name, out string? c) && c != current[e.Name]).ToList();
        if (changes.Count == 0)
        {
            return;
        }

        // Before writing anything, so that a damaged text changes nothing.
        int[] values = changes.Select(e => ToColorRef(colors[e.Name])).ToArray();

        using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath);
        foreach ((string name, _) in changes)
        {
            key.SetValue(name, colors[name]);
        }

        // The registry counts from the next sign-in; this changes them now.
        _ = SetSysColors(changes.Count, changes.Select(e => e.Index).ToArray(), values);
        FileLogger.Info("Windows' selection colours changed.");
    }

    private static int ToColorRef(string text)
    {
        byte[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(byte.Parse).ToArray();
        return parts[0] | (parts[1] << 8) | (parts[2] << 16);
    }

    [DllImport("user32.dll")]
    private static extern int GetSysColor(int index);

    [DllImport("user32.dll")]
    private static extern bool SetSysColors(int count, int[] indexes, int[] colors);
}
