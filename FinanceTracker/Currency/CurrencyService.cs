using System.ComponentModel;
using System.Globalization;
using FinanceTracker.Services;

namespace FinanceTracker.Currency;

public sealed class CurrencyService : ICurrencyService
{
    private static CurrencyService _current = new();

    private readonly IUserSettingsStore? _settingsStore;
    private AppCurrency _currentCurrency;

    public static CurrencyService Current => _current;

    public IReadOnlyList<CurrencyOption> SupportedCurrencies { get; } = new[]
    {
        new CurrencyOption(AppCurrency.Pln, "PLN", "zł", "PLN (zł)"),
        new CurrencyOption(AppCurrency.Eur, "EUR", "€", "EUR (€)"),
        new CurrencyOption(AppCurrency.Usd, "USD", "$", "USD ($)"),
        new CurrencyOption(AppCurrency.Gbp, "GBP", "£", "GBP (£)"),
        new CurrencyOption(AppCurrency.Chf, "CHF", "CHF", "CHF")
    };

    public AppCurrency CurrentCurrency => _currentCurrency;
    public CurrencyOption CurrentOption => ResolveOption(_currentCurrency);
    public string Code => CurrentOption.Code;
    public string Symbol => CurrentOption.Symbol;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? CurrencyChanged;

    public CurrencyService(IUserSettingsStore? settingsStore = null)
    {
        _settingsStore = settingsStore;
        _currentCurrency = settingsStore?.LoadCurrency() ?? AppCurrency.Pln;
    }

    public static void SetCurrent(CurrencyService instance)
    {
        _current = instance ?? throw new ArgumentNullException(nameof(instance));
    }

    public string FormatAmount(decimal amount, CultureInfo culture, string format = "N2") =>
        $"{amount.ToString(format, culture)} {Symbol}";

    public string FormatSignedAmount(decimal amount, CultureInfo culture, bool wholeNumber = false)
    {
        string pattern = wholeNumber ? "+#,##0;-#,##0;0" : "+#,##0.00;-#,##0.00;0.00";
        return $"{amount.ToString(pattern, culture)} {Symbol}";
    }

    public string FormatCompactAmount(double amount, CultureInfo culture)
    {
        double abs = Math.Abs(amount);
        if (abs >= 1_000_000)
        {
            return $"{(amount / 1_000_000d).ToString("0.#", culture)}M {Symbol}";
        }

        if (abs >= 10_000)
        {
            return $"{(amount / 1_000d).ToString("0.#", culture)}k {Symbol}";
        }

        return $"{amount.ToString("N0", culture)} {Symbol}";
    }

    public void SetCurrency(AppCurrency currency)
    {
        if (_currentCurrency == currency)
        {
            return;
        }

        _currentCurrency = currency;
        _settingsStore?.SaveCurrency(currency);

        OnPropertyChanged(nameof(CurrentCurrency));
        OnPropertyChanged(nameof(CurrentOption));
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Symbol));
        CurrencyChanged?.Invoke(this, EventArgs.Empty);
    }

    private CurrencyOption ResolveOption(AppCurrency currency) =>
        SupportedCurrencies.FirstOrDefault(o => o.Currency == currency) ?? SupportedCurrencies[0];

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

