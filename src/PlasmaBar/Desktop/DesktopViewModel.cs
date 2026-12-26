using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ManagedShell.ShellFolders;
using Microsoft.Win32;
using PlasmaBar.Settings;

namespace PlasmaBar.Desktop;

/// <summary>
/// The live contents of the Windows desktop (the user's and the public folder,
/// plus the system icons the user enabled) and where each icon sits.
/// </summary>
public sealed class DesktopViewModel : IDisposable
{
    public const double CellWidth = 96;
    public const double CellHeight = 100;

    private const string HiddenSystemIconsKey =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    private readonly AppSettings _settings;
    private readonly string _publicDirectory;
    private int _columns = 1;
    private int _rows = 1;
    private bool _syncQueued;
    private bool _disposed;

    public DesktopViewModel(AppSettings settings)
    {
        _settings = settings;
        DirectoryPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _publicDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        Folder = OpenFolder();
        QueueSync();
    }

    /// <summary>The user's own desktop folder: where new and dropped files go.</summary>
    public string DirectoryPath { get; }

    public ShellFolder Folder { get; private set; }

    public ObservableCollection<DesktopIconViewModel> Icons { get; } = new();

    /// <summary>Re-reads the desktop, including which system icons are enabled.</summary>
    public void Refresh()
    {
        ShellFolder old = Folder;
        ((INotifyCollectionChanged)old.Files).CollectionChanged -= OnFilesChanged;
        Icons.Clear();
        Folder = OpenFolder();
        old.Dispose();
        QueueSync();
    }

    /// <summary>Lays the icons out for the space that is available to them.</summary>
    public void SetSize(double width, double height)
    {
        int columns = Math.Max(1, (int)(width / CellWidth));
        int rows = Math.Max(1, (int)(height / CellHeight));

        if (columns != _columns || rows != _rows)
        {
            _columns = columns;
            _rows = rows;
            Arrange();
        }
    }

    public DesktopCell CellAt(Point point) => new(
        Math.Clamp((int)(point.X / CellWidth), 0, _columns - 1),
        Math.Clamp((int)(point.Y / CellHeight), 0, _rows - 1));

    /// <summary>Moves icons by whole cells and remembers the whole layout.</summary>
    public void MoveIcons(IReadOnlyCollection<DesktopIconViewModel> moved, int columnDelta, int rowDelta)
    {
        if (columnDelta == 0 && rowDelta == 0)
        {
            return;
        }

        var taken = Icons.Except(moved).Select(i => i.Cell).ToHashSet();
        foreach (DesktopIconViewModel icon in moved)
        {
            var target = new DesktopCell(icon.Cell.Column + columnDelta, icon.Cell.Row + rowDelta);
            SetCell(icon, DesktopGrid.TakeFree(taken, target, _columns, _rows));
        }

        SaveLayout();
    }

    /// <summary>Remembers where files that are about to appear should be placed.</summary>
    public void ReserveCells(IEnumerable<string> paths, DesktopCell start)
    {
        var taken = Icons.Select(i => i.Cell).ToHashSet();
        foreach (string path in paths)
        {
            _settings.DesktopIcons[path] = DesktopGrid.TakeFree(taken, start, _columns, _rows);
        }
    }

    /// <summary>Renames the file behind an icon. Throws an IOException on failure.</summary>
    public void Rename(DesktopIconViewModel icon)
    {
        string? newPath = icon.GetRenamedPath();
        if (newPath is null)
        {
            return;
        }

        // Keep the icon where it is when it comes back under its new name.
        _settings.DesktopIcons[newPath] = icon.Cell;

        if (icon.IsFolder)
        {
            Directory.Move(icon.Path, newPath);
        }
        else
        {
            File.Move(icon.Path, newPath);
        }

        SettingsService.Save(_settings);
    }

    private ShellFolder OpenFolder()
    {
        var folder = new ShellFolder(DirectoryPath, IntPtr.Zero, loadAsync: true);
        ((INotifyCollectionChanged)folder.Files).CollectionChanged += OnFilesChanged;
        return folder;
    }

    private void OnFilesChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueSync();

    private void QueueSync()
    {
        if (_syncQueued)
        {
            return;
        }

        // Loading and bulk copies raise one event per file.
        _syncQueued = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _syncQueued = false;
            if (!_disposed)
            {
                Sync();
            }
        });
    }

    private void Sync()
    {
        var current = Folder.Files.ToHashSet();
        for (int i = Icons.Count - 1; i >= 0; i--)
        {
            if (!current.Contains(Icons[i].File))
            {
                Icons.RemoveAt(i);
            }
        }

        var known = Icons.Select(i => i.File).ToHashSet();
        foreach (ShellFile file in current)
        {
            if (!known.Contains(file) && ShouldShow(file.Path))
            {
                Icons.Add(new DesktopIconViewModel(file));
            }
        }

        Arrange();
        FileLogger.Debug($"Desktop: {Icons.Count} icon(s).");
    }

    private void Arrange()
    {
        // Icons already on screen keep their cell, so a new file never moves them.
        var preferred = new Dictionary<string, DesktopCell>(_settings.DesktopIcons, StringComparer.OrdinalIgnoreCase);
        foreach (DesktopIconViewModel icon in Icons.Where(i => i.IsPlaced))
        {
            preferred.TryAdd(icon.Path, icon.Cell);
        }

        Dictionary<string, DesktopCell> cells = DesktopGrid.Arrange(
            Icons.OrderByDescending(i => i.IsVirtual)
                .ThenByDescending(i => i.IsFolder)
                .ThenBy(i => i.File.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => i.Path),
            preferred,
            _columns,
            _rows);

        foreach (DesktopIconViewModel icon in Icons)
        {
            SetCell(icon, cells[icon.Path]);
        }
    }

    private static void SetCell(DesktopIconViewModel icon, DesktopCell cell)
    {
        icon.Cell = cell;
        icon.IsPlaced = true;
        icon.X = cell.Column * CellWidth;
        icon.Y = cell.Row * CellHeight;
    }

    private void SaveLayout()
    {
        _settings.DesktopIcons = Icons.ToDictionary(
            i => i.Path, i => i.Cell, StringComparer.OrdinalIgnoreCase);
        SettingsService.Save(_settings);
    }

    /// <summary>
    /// The shell's desktop folder also lists the user's profile, OneDrive, Network
    /// and so on. Windows shows only real desktop files and the enabled system icons.
    /// </summary>
    private bool ShouldShow(string path)
    {
        if (!path.StartsWith("::", StringComparison.Ordinal))
        {
            string? parent = Path.GetDirectoryName(path);
            return string.Equals(parent, DirectoryPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(parent, _publicDirectory, StringComparison.OrdinalIgnoreCase);
        }

        string id = path[2..];
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(HiddenSystemIconsKey);
        return key?.GetValue(id) is int hidden
            ? hidden == 0
            : id.Equals(DesktopIconViewModel.RecycleBinId, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        _disposed = true;
        ((INotifyCollectionChanged)Folder.Files).CollectionChanged -= OnFilesChanged;
        Icons.Clear();
        Folder.Dispose();
    }
}
