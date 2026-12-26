using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PlasmaBar.Desktop;

/// <summary>Reads the user's Windows wallpaper settings and turns them into a brush.</summary>
public static class Wallpaper
{
    private const int SpiGetDeskWallpaper = 0x0073;

    /// <summary>The solid colour behind the picture, or on its own without one.</summary>
    public static Color GetBackgroundColor()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
        string[] parts = (key?.GetValue("Background") as string ?? string.Empty).Split(' ');

        return parts.Length == 3 &&
               byte.TryParse(parts[0], out byte r) &&
               byte.TryParse(parts[1], out byte g) &&
               byte.TryParse(parts[2], out byte b)
            ? Color.FromRgb(r, g, b)
            : Colors.Black;
    }

    /// <summary>
    /// Loads the picture for a screen of the given physical size. Safe to call on a
    /// background thread. Returns null when there is no usable picture.
    /// </summary>
    public static Brush? Load(int screenWidth, int screenHeight, double scale)
    {
        var path = new StringBuilder(1024);
        if (!SystemParametersInfo(SpiGetDeskWallpaper, path.Capacity, path, 0) || path.Length == 0)
        {
            return null;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            string style = key?.GetValue("WallpaperStyle") as string ?? "10";
            bool tile = key?.GetValue("TileWallpaper") as string == "1";
            bool center = !tile && style == "0";

            // Read from memory so the wallpaper file is never locked.
            using var stream = new MemoryStream(File.ReadAllBytes(path.ToString()));
            BitmapFrame header = BitmapFrame.Create(
                stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            int width = header.PixelWidth;
            int height = header.PixelHeight;
            stream.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;

            double ratio = Math.Max((double)screenWidth / width, (double)screenHeight / height);
            if (!tile && !center && ratio < 1)
            {
                // Large photos would otherwise cost hundreds of megabytes.
                image.DecodePixelWidth = (int)Math.Ceiling(width * ratio);
            }

            image.EndInit();

            var brush = new ImageBrush(image);

            if (tile || center)
            {
                double w = width / scale;
                double h = height / scale;
                brush.Stretch = Stretch.Fill;
                brush.TileMode = tile ? TileMode.Tile : TileMode.None;
                brush.ViewportUnits = BrushMappingMode.Absolute;
                brush.Viewport = tile
                    ? new Rect(0, 0, w, h)
                    : new Rect((screenWidth / scale - w) / 2, (screenHeight / scale - h) / 2, w, h);
            }
            else
            {
                brush.Stretch = style switch
                {
                    "2" => Stretch.Fill,
                    "6" => Stretch.Uniform,
                    _ => Stretch.UniformToFill
                };
            }

            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            return brush;
        }
        catch (Exception ex)
        {
            FileLogger.Warn($"Could not load the wallpaper \"{path}\".", ex);
            return null;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(int action, int size, StringBuilder value, int flags);
}
