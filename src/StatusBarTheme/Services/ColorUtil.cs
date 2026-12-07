using System.Globalization;
using Microsoft.UI.Xaml.Media;
using StatusBarTheme.Models;
using Windows.UI;

namespace StatusBarTheme.Services;

/// <summary>
/// TranslucentTB stores colours as #RRGGBBAA (alpha last), which is not the
/// order Windows.UI.Color.ToString() produces. Keep the conversion in one place.
/// </summary>
public static class ColorUtil
{
    public static bool TryParse(string? text, out RgbaColor color)
    {
        color = new RgbaColor(0, 0, 0, 0);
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
                    color = new RgbaColor(r, g, b, 255);
                    return true;
                }
                case 4:
                {
                    var r = Expand(value[0]);
                    var g = Expand(value[1]);
                    var b = Expand(value[2]);
                    var a = Expand(value[3]);
                    color = new RgbaColor(r, g, b, a);
                    return true;
                }
                case 6:
                {
                    var rgb = uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    color = new RgbaColor(
                        (byte)(rgb >> 16),
                        (byte)(rgb >> 8),
                        (byte)rgb,
                        255);
                    return true;
                }
                case 8:
                {
                    var rgba = uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    color = new RgbaColor(
                        (byte)(rgba >> 24),
                        (byte)(rgba >> 16),
                        (byte)(rgba >> 8),
                        (byte)rgba);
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

    public static RgbaColor ParseOrTransparent(string? text) =>
        TryParse(text, out var color) ? color : new RgbaColor(0, 0, 0, 0);

    public static string ToHex(RgbaColor color) => color.ToHex();

    public static Color ToColor(RgbaColor color) =>
        Color.FromArgb(color.A, color.R, color.G, color.B);

    public static SolidColorBrush ToBrush(RgbaColor color) => new(ToColor(color));

    private static byte Expand(char c) =>
        byte.Parse(new string(c, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
