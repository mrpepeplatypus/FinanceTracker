using System.Globalization;
using System.Windows.Data;
using FinanceTracker.View.Icons;

namespace FinanceTracker.Converters;

public sealed class SvgIconKeyToImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string iconKey ? SvgIconLoader.GetIcon(iconKey) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

