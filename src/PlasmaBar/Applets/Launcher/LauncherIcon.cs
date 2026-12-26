using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlasmaBar.Applets.Launcher;

/// <summary>Loads the picture the user chose for the launcher button.</summary>
public static class LauncherIcon
{
    /// <summary>File dialog filter for the formats Windows can always read.</summary>
    public const string FileFilter = "Pictures|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif";

    private const int Pixels = 128;

    /// <summary>Returns null when the picture is missing or unreadable.</summary>
    public static Task<ImageSource?> LoadAsync(string path) => Task.Run<ImageSource?>(() =>
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));

            // Icon files hold several sizes; use the largest.
            BitmapFrame frame = BitmapDecoder
                .Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
                .Frames.MaxBy(f => f.PixelWidth)!;

            double scale = Math.Min(1, (double)Pixels / Math.Max(frame.PixelWidth, frame.PixelHeight));

            // A copy, so that a large photo does not stay in memory.
            var image = new WriteableBitmap(new TransformedBitmap(frame, new ScaleTransform(scale, scale)));
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"Could not load the launcher icon \"{path}\".", ex);
            return null;
        }
    });
}
