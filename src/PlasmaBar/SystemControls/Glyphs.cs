namespace PlasmaBar.SystemControls;

/// <summary>Characters of Windows' symbol fonts.</summary>
public static class Glyphs
{
    public const string VolumeMute = "\uE74F";
    public const string VolumeFull = "\uE995";
    public const string Ethernet = "\uE839";
    public const string Offline = "\uF384";

    public static string Volume(int percent, bool muted) =>
        muted ? VolumeMute : percent switch { 0 => "\uE992", < 34 => "\uE993", < 67 => "\uE994", _ => VolumeFull };

    public static string WiFi(int bars) =>
        bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" };

    public static string Battery(int percent, bool charging)
    {
        int step = Math.Clamp(percent, 0, 100) / 10;
        return (charging, step) switch
        {
            (false, 10) => "\uE83F",
            (true, 10) => "\uEA93",
            (true, 9) => "\uE83E",
            (true, _) => ((char)(0xE85A + step)).ToString(),
            _ => ((char)(0xE850 + step)).ToString()
        };
    }
}
