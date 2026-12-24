using System.Globalization;
using System.Windows.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Localization;

namespace FinanceTracker.Converters;

public sealed class LocalizedValueConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length == 0 || values[0] is null)
        {
            return string.Empty;
        }

        var localization = LocalizationService.Current;
        object raw = values[0];

        return raw switch
        {
            AssetClass assetClass => localization.FormatAssetClass(assetClass),
            InvestmentTxType txType => localization.FormatTransactionType(txType),
            SavingsPeriodType periodType => localization.FormatSavingsPeriod(periodType),
            SavingsTxType savingsTxType => localization.FormatSavingsTransactionType(savingsTxType),
            string text => ConvertString(text, localization),
            _ => raw.ToString() ?? string.Empty
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static string ConvertString(string text, ILocalizationService localization)
    {
        if (string.Equals(text, "All", StringComparison.OrdinalIgnoreCase))
        {
            return localization.GetString(LocalizationKeys.FilterAll);
        }

        if (Enum.TryParse<InvestmentTxType>(text, ignoreCase: true, out var txType))
        {
            return localization.FormatTransactionType(txType);
        }

        if (Enum.TryParse<SavingsTxType>(text, ignoreCase: true, out var savingsTxType))
        {
            return localization.FormatSavingsTransactionType(savingsTxType);
        }

        return localization.FormatPriceSource(text);
    }
}

