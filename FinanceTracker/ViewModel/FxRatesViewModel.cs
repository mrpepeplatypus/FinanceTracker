using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Domain;

namespace FinanceTracker.ViewModel;

public partial class FxRateRowViewModel : ObservableObject
{
    public string Currency { get; }

    [ObservableProperty]
    private string _rateText;

    public FxRateRowViewModel(string currency, decimal rateToPln)
    {
        Currency = currency;
        _rateText = rateToPln > 0m ? rateToPln.ToString("0.####", CultureInfo.InvariantCulture) : string.Empty;
    }
}

public partial class FxRatesViewModel : ObservableObject
{
    private static readonly string[] DefaultForeignCurrencies = { "EUR", "USD", "GBP", "CHF" };

    public ObservableCollection<FxRateRowViewModel> Rates { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public IReadOnlyList<FxRateEntry>? Result { get; private set; }
    public event Action<bool>? RequestClose;

    public FxRatesViewModel(IReadOnlyDictionary<string, decimal> currentRates)
    {
        var currencies = new List<string>(DefaultForeignCurrencies);
        foreach (string key in currentRates.Keys)
        {
            string normalized = key.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(normalized) &&
                !string.Equals(normalized, "PLN", StringComparison.OrdinalIgnoreCase) &&
                !currencies.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                currencies.Add(normalized);
            }
        }

        foreach (string currency in currencies)
        {
            currentRates.TryGetValue(currency, out decimal existingRate);
            Rates.Add(new FxRateRowViewModel(currency, existingRate));
        }
    }

    [RelayCommand]
    private void Save()
    {
        var updated = new List<FxRateEntry>();
        DateTime now = DateTime.UtcNow;

        foreach (var row in Rates)
        {
            if (string.IsNullOrWhiteSpace(row.RateText))
            {
                continue;
            }

            if (!DecimalInputParser.TryParse(row.RateText, out decimal rate) || rate <= 0m)
            {
                ErrorMessage = $"FX rate for {row.Currency} must be a positive number.";
                return;
            }

            updated.Add(new FxRateEntry
            {
                Currency = row.Currency,
                RateToPln = rate,
                UpdatedAtUtc = now
            });
        }

        ErrorMessage = string.Empty;
        Result = updated;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(false);
    }
}

