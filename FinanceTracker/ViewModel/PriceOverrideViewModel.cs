using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Domain;
using FinanceTracker.Localization;

namespace FinanceTracker.ViewModel;

public partial class PriceOverrideViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;

    public ObservableCollection<string> AvailableCurrencies { get; } = new() { "PLN", "EUR", "USD", "GBP", "CHF" };

    public bool CanClearOverride { get; }

    [ObservableProperty]
    private string _ticker;

    [ObservableProperty]
    private string _priceText;

    [ObservableProperty]
    private string _currency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public MarketPriceEntry? Result { get; private set; }
    public bool ClearedOverride { get; private set; }
    public event Action<bool>? RequestClose;

    public PriceOverrideViewModel(
        string ticker,
        decimal currentPrice,
        string currency,
        bool hasExistingOverride = false,
        ILocalizationService? localization = null)
    {
        _localization = localization ?? LocalizationService.Current;
        _ticker = ticker.Trim().ToUpperInvariant();
        _priceText = DecimalInputParser.FormatEditable(currentPrice);
        _currency = string.IsNullOrWhiteSpace(currency) ? "PLN" : currency.Trim().ToUpperInvariant();
        if (!AvailableCurrencies.Contains(_currency, StringComparer.OrdinalIgnoreCase))
        {
            AvailableCurrencies.Add(_currency);
        }

        CanClearOverride = hasExistingOverride;
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Ticker))
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.PriceDialogErrorTickerRequired);
            return;
        }

        if (!DecimalInputParser.TryParse(PriceText, out decimal price) || price < 0m)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.PriceDialogErrorPriceNonNegative);
            return;
        }

        ClearedOverride = false;
        Result = new MarketPriceEntry
        {
            Ticker = Ticker.Trim().ToUpperInvariant(),
            Price = price,
            Currency = string.IsNullOrWhiteSpace(Currency) ? "PLN" : Currency.Trim().ToUpperInvariant(),
            UpdatedAtUtc = DateTime.UtcNow,
            IsManualOverride = true
        };

        ErrorMessage = string.Empty;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void ClearOverride()
    {
        Result = null;
        ClearedOverride = true;
        ErrorMessage = string.Empty;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        ClearedOverride = false;
        RequestClose?.Invoke(false);
    }
}
