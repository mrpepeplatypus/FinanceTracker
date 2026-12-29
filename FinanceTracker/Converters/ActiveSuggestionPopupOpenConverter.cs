using System.Globalization;
using System.Windows.Data;

namespace FinanceTracker.Converters;

public sealed class ActiveSuggestionPopupOpenConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 3)
        {
            return false;
        }

        return values[0] is true &&
               values[1] is not null &&
               ReferenceEquals(values[1], values[2]);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

