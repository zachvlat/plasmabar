using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using ManagedShell.WindowsTasks;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// Content of one window-preview popup. A group contributes one card per live
/// window; a single-window app contributes exactly one card.
/// </summary>
public sealed partial class TaskPreviewViewModel : ObservableObject
{
    public TaskPreviewViewModel(TaskGroupViewModel group)
    {
        Group = group;
        AppName = string.IsNullOrWhiteSpace(group.AppName) ? group.DisplayName : group.AppName;
        Icon = group.Icon;

        Header = group.HasMultipleWindows
            ? $"{AppName} — {group.WindowCount} windows"
            : AppName;

        foreach (ApplicationWindow window in group.Windows)
        {
            Cards.Add(new PreviewCardViewModel(window));
        }
    }

    public TaskGroupViewModel Group { get; }

    public string AppName { get; }

    public string Header { get; }

    public ImageSource? Icon { get; }

    public ObservableCollection<PreviewCardViewModel> Cards { get; } = new();
}

/// <summary>One live window shown in a preview popup.</summary>
public sealed class PreviewCardViewModel
{
    public PreviewCardViewModel(ApplicationWindow window)
    {
        Window = window;
        Title = string.IsNullOrWhiteSpace(window.Title)
            ? window.ClassName
            : window.Title;
    }

    public ApplicationWindow Window { get; }

    public IntPtr Handle => Window.Handle;

    public string Title { get; }
}
