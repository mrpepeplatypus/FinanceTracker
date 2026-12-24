using CommunityToolkit.Mvvm.ComponentModel;
using FinanceTracker.Currency;
using FinanceTracker.Localization;

namespace FinanceTracker.ViewModel;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;

    public IReadOnlyList<LanguageOption> AvailableLanguages => _localization.SupportedLanguages;
    public IReadOnlyList<CurrencyOption> AvailableCurrencies => _currency.SupportedCurrencies;

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    [ObservableProperty]
    private CurrencyOption _selectedCurrency;

    public SettingsViewModel(
        ILocalizationService? localization = null,
        ICurrencyService? currency = null)
    {
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;

        _selectedLanguage = ResolveLanguageOption(_localization.CurrentLanguage);
        _selectedCurrency = ResolveCurrencyOption(_currency.CurrentCurrency);

        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (value is null)
        {
            return;
        }

        _localization.SetLanguage(value.Language);
    }

    partial void OnSelectedCurrencyChanged(CurrencyOption value)
    {
        if (value is null)
        {
            return;
        }

        _currency.SetCurrency(value.Currency);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var matching = ResolveLanguageOption(_localization.CurrentLanguage);
        if (!Equals(SelectedLanguage, matching))
        {
            SelectedLanguage = matching;
        }
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        var matching = ResolveCurrencyOption(_currency.CurrentCurrency);
        if (!Equals(SelectedCurrency, matching))
        {
            SelectedCurrency = matching;
        }
    }

    private LanguageOption ResolveLanguageOption(AppLanguage language) =>
        AvailableLanguages.FirstOrDefault(o => o.Language == language) ?? AvailableLanguages[0];

    private CurrencyOption ResolveCurrencyOption(AppCurrency currency) =>
        AvailableCurrencies.FirstOrDefault(o => o.Currency == currency) ?? AvailableCurrencies[0];
}
