using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using StatusBarTheme.Services;

namespace StatusBarTheme.Converters;

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string text ? ColorUtil.ToBrush(ColorUtil.ParseOrTransparent(text)) : new SolidColorBrush();

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
