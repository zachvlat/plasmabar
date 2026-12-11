namespace PlasmaBar.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark
}

public enum AccentSource
{
    Breeze,
    Windows
}

public sealed class AppSettings
{
    /// <summary>Panel height in device-independent pixels (32-64).</summary>
    public int PanelHeight { get; set; } = 44;

    /// <summary>System, Light or Dark.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Breeze blue or the current Windows accent color.</summary>
    public AccentSource AccentSource { get; set; } = AccentSource.Breeze;

    /// <summary>Hide the Explorer taskbar while PlasmaBar is running.</summary>
    public bool HideExplorerTaskbar { get; set; } = true;

    public void Normalize()
    {
        PanelHeight = Math.Clamp(PanelHeight, 32, 64);
    }
}
