using System.Windows.Media;
using PlasmaBar.Settings;

namespace PlasmaBar.Theming;

/// <summary>
/// Windows' own highlight colours. Explorer draws the box dragged over desktop
/// icons with them, and older programs their selected text. They stay in effect
/// after PlasmaBar exits, so the originals are kept in the settings.
/// </summary>
internal static class WindowsSelectionColors
{
    public static void Apply(AppSettings settings, Color accent)
    {
        try
        {
            if (settings.LightDesktopSelection)
            {
                settings.OriginalWindowsColors ??= WindowsColors.Read();
                WindowsColors.Write(new Dictionary<string, string>
                {
                    ["Hilight"] = ToText(AccentPalette.Lighter(accent, 0.5)),
                    ["HilightText"] = ToText(Colors.Black),
                    ["HotTrackingColor"] = ToText(AccentPalette.Lighter(accent, 0.25))
                });
            }
            else if (settings.OriginalWindowsColors is { } original)
            {
                WindowsColors.Write(original);
                settings.OriginalWindowsColors = null;
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not change Windows' selection colours.", ex);
        }
    }

    private static string ToText(Color color) => $"{color.R} {color.G} {color.B}";
}
