using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace AudioRouter.Services;

public static class IconService
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static ImageSource? _appIcon;

    public static ImageSource? GetAppIcon()
    {
        if (_appIcon is not null)
        {
            return _appIcon;
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                using var icon = Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon is not null)
                {
                    _appIcon = FromIcon(icon);
                }
            }
        }
        catch
        {
            // fall through
        }

        return _appIcon;
    }

    public static ImageSource? GetExeIcon(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath))
        {
            return null;
        }

        if (Cache.TryGetValue(exePath, out var cached))
        {
            return cached;
        }

        ImageSource? result = null;
        try
        {
            if (File.Exists(exePath))
            {
                using var icon = Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (icon is not null)
                {
                    result = FromIcon(icon);
                }
            }
        }
        catch
        {
            // no icon available
        }

        Cache[exePath] = result;
        return result;
    }

    public static Drawing.Icon? GetAppDrawingIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                return Drawing.Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static ImageSource FromIcon(Drawing.Icon icon)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }
}
