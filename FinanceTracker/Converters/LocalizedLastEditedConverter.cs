using System.Globalization;
using System.Windows.Data;
using FinanceTracker.Localization;

namespace FinanceTracker.Converters;

public sealed class LocalizedLastEditedConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var localization = LocalizationService.Current;
        if (values.Length == 0 || values[0] is not DateTime editedAt)
        {
            return localization.GetString(LocalizationKeys.CashFlowNotEdited);
        }

        return editedAt.ToString("dd MMM yyyy, HH:mm", localization.CurrentCulture);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

