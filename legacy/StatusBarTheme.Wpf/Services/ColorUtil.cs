using System.Globalization;
using System.Windows.Media;

namespace StatusBarTheme.Services;

/// <summary>
/// TranslucentTB stores colours as #RRGGBBAA (alpha last), which is not the
/// order WPF's Color.ToString() produces. Keep the conversion in one place.
/// </summary>
public static class ColorUtil
{
    public static bool TryParse(string? text, out Color color)
    {
        color = Colors.Transparent;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith('#'))
        {
            value = value[1..];
        }

        try
        {
            switch (value.Length)
            {
                case 3:
                {
                    var r = Expand(value[0]);
                    var g = Expand(value[1]);
                    var b = Expand(value[2]);
                    color = Color.FromArgb(255, r, g, b);
                    return true;
                }
                case 4:
                {
                    var r = Expand(value[0]);
                    var g = Expand(value[1]);
                    var b = Expand(value[2]);
                    var a = Expand(value[3]);
                    color = Color.FromArgb(a, r, g, b);
                    return true;
                }
                case 6:
                {
                    var rgb = uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    color = Color.FromArgb(
                        255,
                        (byte)(rgb >> 16),
                        (byte)(rgb >> 8),
                        (byte)rgb);
                    return true;
                }
                case 8:
                {
                    var rgba = uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    color = Color.FromArgb(
                        (byte)rgba,
                        (byte)(rgba >> 24),
                        (byte)(rgba >> 16),
                        (byte)(rgba >> 8));
                    return true;
                }
            }
        }
        catch
        {
            // ignored, reported through the return value
        }

        return false;
    }

    public static string ToHex(Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    public static SolidColorBrush ToBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static byte Expand(char c) =>
        byte.Parse(new string(c, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
