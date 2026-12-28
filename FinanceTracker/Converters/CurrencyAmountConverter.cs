using System.Globalization;
using System.Windows;
using System.Windows.Data;
using FinanceTracker.Currency;
using FinanceTracker.Localization;

namespace FinanceTracker.Converters;

public sealed class CurrencyAmountConverter : IMultiValueConverter
{
    public static CurrencyAmountConverter Instance { get; } = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length == 0 || values[0] is null || ReferenceEquals(values[0], DependencyProperty.UnsetValue))
        {
            return string.Empty;
        }

        if (!TryToDecimal(values[0], out decimal amount))
        {
            return string.Empty;
        }

        var format = parameter is CurrencyAmountFormat f ? f : CurrencyAmountFormat.Standard;
        var activeCulture = LocalizationService.Current.CurrentCulture;
        var currencyService = CurrencyService.Current;

        return format switch
        {
            CurrencyAmountFormat.Whole => currencyService.FormatAmount(amount, activeCulture, "N0"),
            CurrencyAmountFormat.Signed => currencyService.FormatSignedAmount(amount, activeCulture, wholeNumber: false),
            CurrencyAmountFormat.SignedWhole => currencyService.FormatSignedAmount(amount, activeCulture, wholeNumber: true),
            _ => currencyService.FormatAmount(amount, activeCulture)
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static bool TryToDecimal(object raw, out decimal value)
    {
        switch (raw)
        {
            case decimal d:
                value = d;
                return true;
            case double dbl:
                return TryFromDouble(dbl, out value);
            case float flt:
                return TryFromDouble(flt, out value);
            case int i:
                value = i;
                return true;
            case long l:
                value = l;
                return true;
            case string text:
                return ViewModel.DecimalInputParser.TryParse(text, out value);
            case IConvertible convertible:
                try
                {
                    value = convertible.ToDecimal(CultureInfo.InvariantCulture);
                    return true;
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    value = 0m;
                    return false;
                }
            default:
                value = 0m;
                return false;
        }
    }

    private static bool TryFromDouble(double dbl, out decimal value)
    {
        if (double.IsNaN(dbl) ||
            double.IsInfinity(dbl) ||
            dbl >= (double)decimal.MaxValue ||
            dbl <= (double)decimal.MinValue)
        {
            value = 0m;
            return false;
        }

        try
        {
            value = (decimal)dbl;
            return true;
        }
        catch (OverflowException)
        {
            value = 0m;
            return false;
        }
    }
}

