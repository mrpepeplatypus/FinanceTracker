using System.ComponentModel;
using System.Globalization;

namespace FinanceTracker.Currency;

public interface ICurrencyService : INotifyPropertyChanged
{
    AppCurrency CurrentCurrency { get; }
    CurrencyOption CurrentOption { get; }
    string Code { get; }
    string Symbol { get; }
    IReadOnlyList<CurrencyOption> SupportedCurrencies { get; }

    string FormatAmount(decimal amount, CultureInfo culture, string format = "N2");
    string FormatSignedAmount(decimal amount, CultureInfo culture, bool wholeNumber = false);
    string FormatCompactAmount(double amount, CultureInfo culture);

    event EventHandler? CurrencyChanged;
    void SetCurrency(AppCurrency currency);
}

