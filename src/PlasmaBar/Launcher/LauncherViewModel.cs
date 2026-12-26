using System.Collections.Specialized;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.Common.Helpers;
using ManagedShell.ShellFolders;
using PlasmaBar.Settings;

namespace PlasmaBar.Launcher;

/// <summary>An installed app, as listed in Windows' own Apps folder.</summary>
public sealed record LauncherApp(string Name, string Id, ShellFile File);

public sealed record LauncherPlace(string Name, string Path);

/// <summary>The installed apps, the search box and the user's favorites.</summary>
public sealed partial class LauncherViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _loadedTimer;
    private List<LauncherApp> _apps = new();
    private ShellFolder? _folder;
    private ShellFolder? _loadingFolder;
    private DateTime _loadedAt;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private bool _showFavorites;

    [ObservableProperty]
    private IReadOnlyList<LauncherApp> _results = [];

    [ObservableProperty]
    private LauncherApp? _selected;

    [ObservableProperty]
    private string _emptyText = string.Empty;

    public LauncherViewModel(AppSettings settings)
    {
        _settings = settings;

        // The folder fills in the background, one event per app, and does not say
        // when it is done.
        _loadedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _loadedTimer.Tick += (_, _) => FinishLoading();

        Load();
    }

    public string UserName => Environment.UserName;

    public IReadOnlyList<LauncherPlace> Places { get; } = new[]
        {
            new LauncherPlace("Home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            new LauncherPlace("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            new LauncherPlace("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            new LauncherPlace("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            new LauncherPlace("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic))
        }
        .Where(p => p.Path.Length > 0)
        .ToArray();

    /// <summary>Resets the view each time the launcher opens, and picks up new apps.</summary>
    public void Opening()
    {
        Query = string.Empty;
        ShowFavorites = _settings.FavoriteApps.Count > 0;
        UpdateResults();

        if (DateTime.UtcNow - _loadedAt > MaxAge)
        {
            Load();
        }
    }

    public bool IsFavorite(LauncherApp app) =>
        _settings.FavoriteApps.Contains(app.Id, StringComparer.OrdinalIgnoreCase);

    public void ToggleFavorite(LauncherApp app)
    {
        if (_settings.FavoriteApps.RemoveAll(id => id.Equals(app.Id, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            _settings.FavoriteApps.Add(app.Id);
        }

        SettingsService.Save(_settings);
        UpdateResults();
    }

    public static void Launch(LauncherApp app, bool asAdministrator = false)
    {
        FileLogger.Info($"Launcher: starting \"{app.Name}\" ({app.Id}).");
        if (!ShellHelper.StartProcess("appx:" + app.Id, verb: asAdministrator ? "runas" : string.Empty))
        {
            FileLogger.Warn($"Launcher: could not start \"{app.Name}\".");
        }
    }

    public void MoveSelection(int offset)
    {
        if (Results.Count > 0)
        {
            int index = Selected is null ? -1 : Results.ToList().IndexOf(Selected);
            Selected = Results[Math.Clamp(index + offset, 0, Results.Count - 1)];
        }
    }

    partial void OnQueryChanged(string value) => UpdateResults();

    partial void OnShowFavoritesChanged(bool value) => UpdateResults();

    private void UpdateResults()
    {
        if (!string.IsNullOrWhiteSpace(Query))
        {
            Results = _apps
                .Select(app => (App: app, Score: AppSearch.Score(app.Name, Query)))
                .Where(r => r.Score > 0)
                .OrderByDescending(r => r.Score)
                .ThenBy(r => r.App.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(r => r.App)
                .ToList();
            Selected = Results.FirstOrDefault();
            EmptyText = "No matching apps";
        }
        else if (ShowFavorites)
        {
            Results = _settings.FavoriteApps
                .Select(id => _apps.Find(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                .OfType<LauncherApp>()
                .ToList();
            Selected = null;
            EmptyText = "Right-click an app to add it to Favorites";
        }
        else
        {
            Results = _apps;
            Selected = null;
            EmptyText = "Loading apps…";
        }
    }

    private void Load()
    {
        if (_loadingFolder is not null)
        {
            return;
        }

        _loadedAt = DateTime.UtcNow;
        _loadingFolder = new ShellFolder("shell:AppsFolder", IntPtr.Zero, loadAsync: true);
        ((INotifyCollectionChanged)_loadingFolder.Files).CollectionChanged += OnFilesChanged;
        _loadedTimer.Start();
    }

    private void OnFilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _loadedTimer.Stop();
        _loadedTimer.Start();
    }

    private void FinishLoading()
    {
        if (_loadingFolder is null || _loadingFolder.Files.Count == 0)
        {
            return;
        }

        _loadedTimer.Stop();
        ((INotifyCollectionChanged)_loadingFolder.Files).CollectionChanged -= OnFilesChanged;

        string? selectedId = Selected?.Id;
        _apps = _loadingFolder.Files
            .Select(f => new LauncherApp(f.DisplayName, f.FileName, f))
            .Where(a => a.Name.Length > 0 && a.Id.Length > 0)
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        ShellFolder? old = _folder;
        _folder = _loadingFolder;
        _loadingFolder = null;

        UpdateResults();
        Selected = Results.FirstOrDefault(a => a.Id == selectedId) ?? Selected;
        old?.Dispose();

        FileLogger.Info($"Launcher: {_apps.Count} app(s) found.");
    }

    public void Dispose()
    {
        _loadedTimer.Stop();
        _loadingFolder?.Dispose();
        _folder?.Dispose();
    }
}
