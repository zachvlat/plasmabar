using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.ShellFolders;

namespace PlasmaBar.Desktop;

/// <summary>One desktop icon. The live shell item supplies its name and image.</summary>
public sealed partial class DesktopIconViewModel : ObservableObject
{
    public const string RecycleBinId = "{645FF040-5081-101B-9F08-00AA002F954E}";

    [ObservableProperty]
    private double _x;

    [ObservableProperty]
    private double _y;

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _editName = string.Empty;

    public DesktopIconViewModel(ShellFile file)
    {
        File = file;
        Path = file.Path;
        IsVirtual = Path.StartsWith("::", StringComparison.Ordinal);
        IsFolder = !IsVirtual && file.IsFolder;
    }

    public ShellFile File { get; }

    /// <summary>Full path, or "::{CLSID}" for items such as the Recycle Bin.</summary>
    public string Path { get; }

    public bool IsVirtual { get; }

    public bool IsFolder { get; }

    public bool IsRecycleBin => IsVirtual && Path.Contains(RecycleBinId, StringComparison.OrdinalIgnoreCase);

    public DesktopCell Cell { get; set; }

    /// <summary>False until the icon has been given its first cell.</summary>
    public bool IsPlaced { get; set; }

    public void BeginRename()
    {
        if (!IsVirtual)
        {
            EditName = File.DisplayName;
            IsRenaming = true;
        }
    }

    /// <summary>
    /// The path the current edit leads to, or null when nothing changes. Windows
    /// hides some extensions; a hidden one is kept so a rename cannot drop it.
    /// </summary>
    public string? GetRenamedPath()
    {
        string name = EditName.Trim();
        if (name.Length == 0 || name == File.DisplayName)
        {
            return null;
        }

        string extension = IsFolder ? string.Empty : System.IO.Path.GetExtension(Path);
        if (extension.Length > 0 &&
            !File.DisplayName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            name += extension;
        }

        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new IOException("A file name can't contain any of these characters: \\ / : * ? \" < > |");
        }

        return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, name);
    }
}
