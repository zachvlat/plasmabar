using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using PlasmaBar.Settings;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;

namespace PlasmaBar.Theming;

/// <summary>
/// Swaps the Breeze resource dictionary and applies accent color, font and the
/// Windows light/dark preference. All panel visuals use DynamicResource, so a
/// theme can be re-applied live.
/// </summary>
public sealed class ThemeManager : IDisposable
{
    private const string DarkThemeUri = "pack://application:,,,/PlasmaBar;component/Theming/BreezeDark.xaml";
    private const string LightThemeUri = "pack://application:,,,/PlasmaBar;component/Theming/BreezeLight.xaml";

    private static readonly Color BreezeAccent = Color.FromRgb(0x3D, 0xAE, 0xE9);

    private readonly AppSettings _settings;
    private (bool Dark, Color Accent, SelectionColor Selection)? _applied;
    private bool _disposed;

    public ThemeManager(AppSettings settings)
    {
        _settings = settings;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void Apply()
    {
        Application? app = Application.Current;
        if (app is null)
        {
            return;
        }

        WindowsSelectionColors.Apply(_settings, ResolveAccent());

        bool dark = ResolveIsDark();

        // Windows announces many unrelated changes the same way.
        (bool, Color, SelectionColor) look = (dark, ResolveAccent(), _settings.SelectionColor);
        if (look == _applied)
        {
            return;
        }

        _applied = look;

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(dark ? DarkThemeUri : LightThemeUri, UriKind.Absolute)
        };

        var merged = app.Resources.MergedDictionaries;
        int index = FindThemeDictionaryIndex(merged);

        if (index >= 0)
        {
            merged[index] = dictionary;
        }
        else
        {
            merged.Insert(0, dictionary);
        }

        // These override the dictionary's neutral versions of the same brushes.
        foreach ((string key, SolidColorBrush brush) in AccentPalette.Create(
                     ResolveAccent(), dark, _settings.SelectionColor == SelectionColor.LightAccent, key => ((SolidColorBrush)dictionary[key]).Color))
        {
            app.Resources[key] = brush;
        }

        app.Resources["PanelFontFamily"] = ResolvePanelFont();

        FileLogger.Info($"Theme applied: {(dark ? "dark" : "light")}, accent {ResolveAccentSourceName()}.");
    }

    private bool ResolveIsDark()
    {
        return _settings.Theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => !IsWindowsLightTheme()
        };
    }

    private static bool IsWindowsLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            object? value = key?.GetValue("AppsUseLightTheme");
            if (value is int i)
            {
                return i != 0;
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not read the Windows theme preference.", ex);
        }

        // Plasma's default is dark; use that when the preference is unavailable.
        return false;
    }

    private Color ResolveAccent()
    {
        if (_settings.AccentSource == AccentSource.Windows)
        {
            Color? windowsAccent = TryGetWindowsAccent();
            if (windowsAccent.HasValue)
            {
                return windowsAccent.Value;
            }
        }

        return BreezeAccent;
    }

    private string ResolveAccentSourceName() =>
        _settings.AccentSource == AccentSource.Windows && TryGetWindowsAccent().HasValue
            ? "Windows"
            : "Breeze";

    private static Color? TryGetWindowsAccent()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            object? value = key?.GetValue("AccentColor");

            if (value is int raw)
            {
                // DWM stores the accent as 0xAABBGGRR.
                byte r = (byte)(raw & 0xFF);
                byte g = (byte)((raw >> 8) & 0xFF);
                byte b = (byte)((raw >> 16) & 0xFF);
                byte a = (byte)((raw >> 24) & 0xFF);

                if (r == 0 && g == 0 && b == 0)
                {
                    return null;
                }

                return Color.FromArgb(a == 0 ? (byte)255 : a, r, g, b);
            }
        }
        catch (Exception ex)
        {
            FileLogger.Warn("Could not read the Windows accent color.", ex);
        }

        return null;
    }

    private static FontFamily ResolvePanelFont()
    {
        try
        {
            foreach (FontFamily family in Fonts.SystemFontFamilies)
            {
                if (string.Equals(family.Source, "Noto Sans", StringComparison.OrdinalIgnoreCase))
                {
                    return family;
                }
            }
        }
        catch
        {
            // Fall through to Segoe UI.
        }

        return new FontFamily("Segoe UI");
    }

    private static int FindThemeDictionaryIndex(Collection<ResourceDictionary> merged)
    {
        for (int i = 0; i < merged.Count; i++)
        {
            Uri? source = merged[i].Source;
            string? text = source?.OriginalString;

            if (text is not null &&
                text.Contains("/Theming/Breeze", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Category is UserPreferenceCategory.General or
            UserPreferenceCategory.Color or
            UserPreferenceCategory.VisualStyle)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(Apply));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
