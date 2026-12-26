using System.Windows.Media;

namespace PlasmaBar.Theming;

/// <summary>Derives every accent-coloured brush from one accent colour.</summary>
public static class AccentPalette
{
    private const double MinimumContrast = 3;
    private const double MinimumTextContrast = 4.5;

    /// <summary>
    /// Surfaces take a little of the accent; highlights take a lot, but never so
    /// much that text on them becomes hard to read.
    /// </summary>
    private static readonly Dictionary<string, double> SurfaceTint = new()
    {
        ["PanelBackgroundBrush"] = 0.10,
        ["PopupBackgroundBrush"] = 0.10,
        ["PreviewSurfaceBrush"] = 0.10,
        ["PreviewThumbnailBackgroundBrush"] = 0.10,
        ["PreviewCloseBackgroundBrush"] = 0.10,
        ["IndicatorMutedBrush"] = 0.35
    };

    private static readonly Dictionary<string, byte> AccentAlpha = new()
    {
        ["TaskHoverBrush"] = 0x33,
        ["TaskRunningBrush"] = 0x1F,
        ["TaskActiveBrush"] = 0x59,
        ["ItemBackgroundBrush"] = 0x1F,
        ["AccentSelectionBrush"] = 0x66,
        ["PanelBorderBrush"] = 0x4D,
        ["PopupBorderBrush"] = 0x66,
        ["PreviewBorderBrush"] = 0x66
    };

    public static Dictionary<string, SolidColorBrush> Create(
        Color accent, bool dark, bool lightSelection, Func<string, Color> themeColor)
    {
        accent = EnsureVisible(accent, themeColor("PreviewSurfaceBrush"), dark);

        var brushes = new Dictionary<string, SolidColorBrush>
        {
            ["AccentBrush"] = Brush(accent),
            ["AccentTextBrush"] = Brush(
                Contrast(accent, Colors.White) >= Contrast(accent, Colors.Black) ? Colors.White : Colors.Black)
        };

        foreach ((string key, double amount) in SurfaceTint)
        {
            brushes[key] = Brush(Blend(themeColor(key), accent, amount));
        }

        foreach ((string key, byte alpha) in AccentAlpha)
        {
            brushes[key] = Brush(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
        }

        Color text = themeColor("TextBrush");
        Color popup = Over(brushes["PopupBackgroundBrush"].Color, themeColor("PreviewSurfaceBrush"));
        Color selection = brushes["AccentSelectionBrush"].Color;
        if (lightSelection)
        {
            // Solid, so that the background does not dull it.
            selection = Blend(accent, Colors.White, dark ? 0.25 : 0.6);
            for (int i = 0; i < 30 && Contrast(text, selection) < MinimumTextContrast; i++)
            {
                selection = Blend(selection, dark ? Colors.Black : Colors.White, 0.03);
            }
        }

        while (selection.A > 0x20 && Contrast(text, Over(selection, popup)) < MinimumTextContrast)
        {
            selection.A -= 4;
        }

        Color subtle = themeColor("SubtleTextBrush");
        for (int i = 0; i < 10 && Contrast(subtle, Over(selection, popup)) < MinimumTextContrast; i++)
        {
            subtle = Blend(subtle, text, 0.15);
        }

        brushes["AccentSelectionBrush"] = Brush(selection);
        if (lightSelection)
        {
            brushes["TaskActiveBrush"] = Brush(selection);
        }

        brushes["SubtleTextBrush"] = Brush(subtle);
        return brushes;
    }

    public static Color Lighter(Color accent, double amount) => Blend(accent, Colors.White, amount);

    /// <summary>Lightens (or darkens) an accent that would vanish into the background.</summary>
    private static Color EnsureVisible(Color accent, Color surface, bool dark)
    {
        Color result = Color.FromRgb(accent.R, accent.G, accent.B);
        for (int i = 0; i < 10 && Contrast(result, surface) < MinimumContrast; i++)
        {
            result = Blend(result, dark ? Colors.White : Colors.Black, 0.15);
        }

        return result;
    }

    /// <summary>Moves a colour towards another one and keeps its transparency.</summary>
    private static Color Blend(Color from, Color to, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(from.A, Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }

    /// <summary>The colour seen when a translucent colour lies on a solid one.</summary>
    private static Color Over(Color top, Color bottom) =>
        Blend(Color.FromRgb(bottom.R, bottom.G, bottom.B), top, top.A / 255.0);

    /// <summary>WCAG contrast ratio, from 1 (same) to 21 (black on white).</summary>
    private static double Contrast(Color a, Color b)
    {
        double x = Luminance(a);
        double y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
