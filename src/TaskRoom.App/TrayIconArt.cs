using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TaskRoom.App;

/// <summary>托盘图标：蓝色圆角方块里两个错开的小窗口，代码画出来，不需要图片文件。</summary>
internal static class TrayIconArt
{
    public static Icon Create()
    {
        const int size = 64;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(0x1A, 0x73, 0xE8));
            g.FillPath(bg, Rounded(new RectangleF(2, 2, size - 4, size - 4), 14));
            using var back = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
            using var front = new SolidBrush(Color.White);
            g.FillPath(back, Rounded(new RectangleF(13, 13, 28, 22), 4));
            g.FillPath(front, Rounded(new RectangleF(23, 27, 28, 22), 4));
        }
        IntPtr h = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(h).Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    /// <summary>同一个图标，给窗口标题栏和任务栏用。</summary>
    public static System.Windows.Media.ImageSource Image()
    {
        using var icon = Create();
        var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();
        return image;
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
