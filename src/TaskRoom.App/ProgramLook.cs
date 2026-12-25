using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaskRoom.App;

/// <summary>给人看的程序名和图标。名字用程序自己写的（例如「记事本」），没有时用文件名。</summary>
internal static class ProgramLook
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static string Name(string? path, string exe)
    {
        string plain = Path.GetFileNameWithoutExtension(exe);
        if (path is null) return plain;
        lock (Names)
        {
            if (Names.TryGetValue(path, out string? known)) return known;
            string name = plain;
            try
            {
                if (FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and <= 40 } d) name = d;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 读不到就用文件名。
            }
            return Names[path] = name;
        }
    }

    public static ImageSource? Icon(string? path)
    {
        if (path is null) return null;
        lock (Icons)
        {
            if (Icons.TryGetValue(path, out var known)) return known;
            ImageSource? image = null;
            try
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                // 没有图标照样能选。
            }
            return Icons[path] = image;
        }
    }
}
