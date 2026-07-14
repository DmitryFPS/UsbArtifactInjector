using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UsbArtifactInjector;

public static class AppBranding
{
    public static ImageSource? LoadLogo(int decodePixelWidth = 256)
    {
        foreach (var path in GetCandidatePaths())
        {
            var source = TryLoadFromPath(path, decodePixelWidth);
            if (source is not null)
            {
                return source;
            }
        }

        return TryLoadPackResource(decodePixelWidth);
    }

    private static IEnumerable<string> GetCandidatePaths()
    {
        var baseDirectory = AppContext.BaseDirectory;
        yield return Path.Combine(baseDirectory, "Assets", "app.ico");
        yield return Path.Combine(baseDirectory, "Assets", "app-icon.png");

        var siblingAudit = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "IdeaProjects", "UsbForensicAudit", "Assets", "app.ico");
        yield return siblingAudit;
        yield return Path.Combine(Path.GetDirectoryName(siblingAudit)!, "app-icon.png");

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            var candidate = Path.Combine(current.FullName, "Assets", "app.ico");
            yield return candidate;
            current = current.Parent;
        }
    }

    private static ImageSource? TryLoadFromPath(string path, int decodePixelWidth)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                ? LoadIconFile(path, decodePixelWidth)
                : LoadBitmapFile(path, decodePixelWidth);
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? TryLoadPackResource(int decodePixelWidth)
    {
        foreach (var uri in new[]
                 {
                     "pack://application:,,,/Assets/app-icon.png",
                     "pack://application:,,,/Assets/app.ico"
                 })
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(uri, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = decodePixelWidth;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                // next
            }
        }

        return null;
    }

    private static ImageSource LoadIconFile(string path, int decodePixelWidth)
    {
        using var stream = File.OpenRead(path);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        buffer.Position = 0;
        var decoder = new IconBitmapDecoder(buffer, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames
            .OrderByDescending(f => f.PixelWidth)
            .FirstOrDefault(f => f.PixelWidth <= decodePixelWidth)
            ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
        frame.Freeze();
        return frame;
    }

    private static ImageSource LoadBitmapFile(string path, int decodePixelWidth)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = decodePixelWidth;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
