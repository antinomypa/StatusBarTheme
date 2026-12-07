using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace StatusBarTheme.Services;

public static class AppIcon
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>Draws the app's taskbar-like mark at runtime.</summary>
    public static Icon Create()
    {
        using var bitmap = new Bitmap(64, 64);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        var body = new RectangleF(4, 14, 56, 36);
        using var path = RoundedRectangle(body, 10f);
        using var gradient = new LinearGradientBrush(
            body,
            Color.FromArgb(255, 91, 140, 255),
            Color.FromArgb(255, 168, 107, 255),
            25f);
        graphics.FillPath(gradient, path);

        using var linePen = new Pen(Color.FromArgb(235, 255, 255, 255), 4f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        graphics.DrawLine(linePen, 16, 31, 48, 31);

        using var dotBrush = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        graphics.FillEllipse(dotBrush, 15, 38, 6, 6);
        graphics.FillEllipse(dotBrush, 27, 38, 6, 6);
        graphics.FillEllipse(dotBrush, 39, 38, 6, 6);

        return Icon.FromHandle(bitmap.GetHicon());
    }

    public static void DestroyHandle(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();

        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }
}
