using System.Collections.ObjectModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;

namespace FinanceTracker.ViewModel;

public partial class TransactionEditorViewModel : ObservableObject, IDisposable
{
    private readonly int _editingId;
    private readonly InvestmentTransaction? _original;
    private readonly Dictionary<string, decimal> _fxRates;
    private readonly Dictionary<string, decimal> _heldQuantities;
    private readonly IReadOnlyCollection<InvestmentTransaction>? _existingTransactions;
    private readonly bool _validateHeldQuantities;
    private readonly IMarketDataService? _marketDataService;
    private readonly IFxRateService? _fxRateService;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _autoFxCts;

    public bool IsEditMode => _editingId > 0;
    public string DialogTitle => _localization.GetString(
        IsEditMode ? LocalizationKeys.TxDialogEditTitle : LocalizationKeys.TxDialogAddTitle);

    public IReadOnlyList<InvestmentTxType> AvailableTypes { get; } = Enum.GetValues<InvestmentTxType>();
    public IReadOnlyList<AssetClass> AvailableAssetClasses { get; } = Enum.GetValues<AssetClass>();
    public ObservableCollection<string> AvailableCurrencies { get; } = new() { "PLN", "EUR", "USD", "GBP", "CHF" };
    public ObservableCollection<string> KnownTickers { get; } = new();

    [ObservableProperty]
    private DateTime? _date = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequiresTickerAndAsset))]
    [NotifyPropertyChangedFor(nameof(ShowsQuantity))]
    [NotifyPropertyChangedFor(nameof(ShowsTax))]
    [NotifyPropertyChangedFor(nameof(PriceLabel))]
    private InvestmentTxType _type = InvestmentTxType.Buy;

    [ObservableProperty]
    private string _ticker = string.Empty;

    [ObservableProperty]
    private AssetClass _assetClass = AssetClass.Etf;

    [ObservableProperty]
    private string _quantityText = "1";

    [ObservableProperty]
    private string _unitPriceText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForeignCurrency))]
    [NotifyPropertyChangedFor(nameof(CanFetchFxRate))]
    private string _currency = "PLN";

    [ObservableProperty]
    private string _exchangeRateText = "1";

    [ObservableProperty]
    private string _feeText = "0";

    [ObservableProperty]
    private string _taxText = "0";

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FetchButtonLabel))]
    [NotifyPropertyChangedFor(nameof(CanFetchQuote))]
    [NotifyPropertyChangedFor(nameof(CanFetchFxRate))]
    private bool _isFetchingMarketData;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFetchStatus))]
    private string _fetchStatusMessage = string.Empty;

    public bool RequiresTickerAndAsset =>
        Type is InvestmentTxType.Buy or InvestmentTxType.Sell or InvestmentTxType.Dividend or InvestmentTxType.Interest;

    public bool ShowsQuantity => Type is InvestmentTxType.Buy or InvestmentTxType.Sell;
    public bool ShowsTax => Type is InvestmentTxType.Sell or InvestmentTxType.Dividend or InvestmentTxType.Interest;
    public bool IsForeignCurrency => !string.Equals(Currency, "PLN", StringComparison.OrdinalIgnoreCase);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasFetchStatus => !string.IsNullOrWhiteSpace(FetchStatusMessage);
    public bool HasMarketDataService => _marketDataService is not null;
    public bool HasFxRateService => _fxRateService is not null;
    public bool CanFetchQuote => HasMarketDataService && !IsFetchingMarketData;
    public bool CanFetchFxRate => HasFxRateService && IsForeignCurrency && !IsFetchingMarketData;
    public string FetchButtonLabel => IsFetchingMarketData
        ? "..."
        : _localization.GetString(LocalizationKeys.TxDialogFetchButton);

    public string PriceLabel => Type switch
    {
        InvestmentTxType.Buy or InvestmentTxType.Sell => _localization.GetString(LocalizationKeys.TxDialogPriceUnit),
        InvestmentTxType.Dividend or InvestmentTxType.Interest => _localization.GetString(LocalizationKeys.TxDialogPriceGross),
        _ => _localization.GetString(LocalizationKeys.TxDialogPriceAmount)
    };

    public InvestmentTransaction? Result { get; private set; }
    public event Action<bool>? RequestClose;

    public TransactionEditorViewModel(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null,
        IMarketDataService? marketDataService = null,
        IFxRateService? fxRateService = null,
        ILocalizationService? localization = null,
        IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null)
    {
        _original = existing;
        _marketDataService = marketDataService;
        _fxRateService = fxRateService;
        _localization = localization ?? LocalizationService.Current;
        _existingTransactions = existingTransactions;
        _fxRates = fxRates is not null
            ? new Dictionary<string, decimal>(fxRates, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        _validateHeldQuantities = heldQuantities is not null || existingTransactions is not null;
        _heldQuantities = heldQuantities is not null
            ? new Dictionary<string, decimal>(heldQuantities, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        if (knownTickers is not null)
        {
            foreach (string ticker in knownTickers.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                KnownTickers.Add(ticker);
            }
        }

        if (existing is not null)
        {
            _editingId = existing.Id;
            _date = existing.Date.ToDateTime(TimeOnly.MinValue);
            _type = existing.Type;
            _ticker = existing.Ticker;
            _assetClass = existing.AssetClass;
            _quantityText = DecimalInputParser.FormatEditable(existing.Quantity > 0m ? existing.Quantity : 1m);
            _unitPriceText = DecimalInputParser.FormatEditable(existing.UnitPrice);
            _currency = string.IsNullOrWhiteSpace(existing.Currency) ? "PLN" : existing.Currency.Trim().ToUpperInvariant();
            EnsureCurrencyAvailable(_currency);
            _exchangeRateText = DecimalInputParser.FormatEditable(existing.ExchangeRateToPln > 0m ? existing.ExchangeRateToPln : 1m);
            _feeText = DecimalInputParser.FormatEditable(existing.Fee);
            _taxText = DecimalInputParser.FormatEditable(existing.Tax);
            _notes = existing.Notes;
        }
    }

    partial void OnDateChanged(DateTime? value)
    {
        if (!IsEditMode && !IsFetchingMarketData && IsForeignCurrency && value.HasValue)
        {
            _ = AutoFetchFxRateAsync(Currency, DateOnly.FromDateTime(value.Value));
        }
    }

    partial void OnCurrencyChanged(string value)
    {
        string normalized = string.IsNullOrWhiteSpace(value) ? "PLN" : value.Trim().ToUpperInvariant();
        if (string.Equals(normalized, "PLN", StringComparison.OrdinalIgnoreCase))
        {
            CancelPendingAutoFx();
            ExchangeRateText = "1";
            return;
        }

        if (_fxRates.TryGetValue(normalized, out decimal cachedRate) && cachedRate > 0m)
        {
            ExchangeRateText = DecimalInputParser.FormatEditable(cachedRate, "0.####");
        }
        else
        {
            ExchangeRateText = string.Empty;
        }

        if (!IsFetchingMarketData && _fxRateService is not null)
        {
            DateOnly txDate = Date.HasValue
                ? DateOnly.FromDateTime(Date.Value)
                : DateOnly.FromDateTime(DateTime.Today);
            _ = AutoFetchFxRateAsync(normalized, txDate);
        }
    }

    partial void OnTypeChanged(InvestmentTxType value)
    {
        if (value is InvestmentTxType.Deposit or InvestmentTxType.Withdrawal)
        {
            AssetClass = AssetClass.Cash;
            QuantityText = "1";
            TaxText = "0";
        }
        else if (value is InvestmentTxType.Dividend or InvestmentTxType.Interest)
        {
            QuantityText = "1";
        }
    }

    [RelayCommand]
    private async Task FetchQuoteAsync()
    {
        if (!CanFetchQuote || _marketDataService is null)
        {
            return;
        }

        string normalizedTicker = Ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedTicker))
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorEnterTickerFirst);
            return;
        }

        CancelPendingAutoFx();
        ErrorMessage = string.Empty;
        FetchStatusMessage = string.Empty;
        IsFetchingMarketData = true;
        try
        {
            DateOnly txDate = Date.HasValue
                ? DateOnly.FromDateTime(Date.Value)
                : DateOnly.FromDateTime(DateTime.Today);

            MarketQuote? quote = await _marketDataService.GetHistoricalCloseAsync(normalizedTicker, txDate);
            if (quote is null)
            {
                ErrorMessage = _localization.Format(LocalizationKeys.TxDialogErrorNoQuoteFound, normalizedTicker);
                return;
            }

            EnsureCurrencyAvailable(quote.Currency);
            Ticker = quote.Ticker;
            Currency = quote.Currency;
            UnitPriceText = DecimalInputParser.FormatEditable(quote.Price);

            if (quote.SuggestedAssetClass.HasValue && !IsEditMode)
            {
                AssetClass = quote.SuggestedAssetClass.Value;
            }

            decimal? fxRate = null;
            if (!string.Equals(quote.Currency, "PLN", StringComparison.OrdinalIgnoreCase) && _fxRateService is not null)
            {
                try
                {
                    fxRate = await _fxRateService.GetRateToPlnAsync(quote.Currency, txDate);
                    if (fxRate is > 0m)
                    {
                        ExchangeRateText = DecimalInputParser.FormatEditable(fxRate.Value, "0.####");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    // Keep the fetched quote even if NBP is temporarily unreachable.
                }
            }

            FetchStatusMessage = fxRate is > 0m
                ? _localization.Format(LocalizationKeys.TxDialogFetchedWithFx, quote.Ticker, quote.Price, quote.Currency, fxRate.Value)
                : _localization.Format(LocalizationKeys.TxDialogFetchedWithoutFx, quote.Ticker, quote.Price, quote.Currency);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorYahooUnreachable);
        }
        finally
        {
            IsFetchingMarketData = false;
        }
    }

    [RelayCommand]
    private async Task FetchFxRateAsync()
    {
        if (!CanFetchFxRate || _fxRateService is null)
        {
            return;
        }

        string normalizedCurrency = Currency.Trim().ToUpperInvariant();
        CancelPendingAutoFx();
        ErrorMessage = string.Empty;
        FetchStatusMessage = string.Empty;
        IsFetchingMarketData = true;
        try
        {
            DateOnly txDate = Date.HasValue
                ? DateOnly.FromDateTime(Date.Value)
                : DateOnly.FromDateTime(DateTime.Today);

            decimal? rate = await _fxRateService.GetRateToPlnAsync(normalizedCurrency, txDate);
            if (rate is > 0m)
            {
                ExchangeRateText = DecimalInputParser.FormatEditable(rate.Value, "0.####");
                FetchStatusMessage = _localization.Format(LocalizationKeys.TxDialogNbpFetched, normalizedCurrency, txDate, rate.Value);
            }
            else
            {
                ErrorMessage = _localization.Format(LocalizationKeys.TxDialogErrorNbpNotFound, normalizedCurrency, txDate);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorNbpUnreachable);
        }
        finally
        {
            IsFetchingMarketData = false;
        }
    }

    private async Task AutoFetchFxRateAsync(string currency, DateOnly txDate)
    {
        if (_fxRateService is null || string.Equals(currency, "PLN", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        CancelPendingAutoFx();
        var cts = new CancellationTokenSource();
        _autoFxCts = cts;

        try
        {
            decimal? rate = await _fxRateService.GetRateToPlnAsync(currency, txDate, cts.Token);
            if (cts.IsCancellationRequested ||
                !string.Equals(Currency.Trim(), currency, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (rate is > 0m)
            {
                ExchangeRateText = DecimalInputParser.FormatEditable(rate.Value, "0.####");
                FetchStatusMessage = _localization.Format(LocalizationKeys.TxDialogNbpFetched, currency, txDate, rate.Value);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            // Keep cached or manual FX rate when offline or superseded by a newer selection.
        }
    }

    private void CancelPendingAutoFx()
    {
        _autoFxCts?.Cancel();
        _autoFxCts?.Dispose();
        _autoFxCts = null;
    }

    private void EnsureCurrencyAvailable(string currency)
    {
        if (!string.IsNullOrWhiteSpace(currency) &&
            !AvailableCurrencies.Contains(currency, StringComparer.OrdinalIgnoreCase))
        {
            AvailableCurrencies.Add(currency.Trim().ToUpperInvariant());
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (!Date.HasValue)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorInvalidDate);
            return;
        }

        decimal quantity = 1m;
        string normalizedTicker = Ticker?.Trim().ToUpperInvariant() ?? string.Empty;

        if (Type is InvestmentTxType.Buy or InvestmentTxType.Sell)
        {
            if (string.IsNullOrWhiteSpace(normalizedTicker))
            {
                ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorTickerRequired);
                return;
            }

            if (!DecimalInputParser.TryParse(QuantityText, out quantity) || quantity <= 0m)
            {
                ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorQuantityPositive);
                return;
            }

            if (Type == InvestmentTxType.Sell && _validateHeldQuantities)
            {
                DateOnly sellDate = DateOnly.FromDateTime(Date.Value);
                decimal availableQty = ResolveAvailableQuantityForSell(normalizedTicker, sellDate);
                if (quantity > availableQty)
                {
                    ErrorMessage = _localization.Format(LocalizationKeys.TxDialogErrorOversell, quantity, normalizedTicker, availableQty);
                    return;
                }
            }
        }

        if (!DecimalInputParser.TryParse(UnitPriceText, out decimal unitPrice) ||
            unitPrice < 0m ||
            (Type is InvestmentTxType.Deposit or InvestmentTxType.Withdrawal or InvestmentTxType.Dividend or InvestmentTxType.Interest && unitPrice <= 0m))
        {
            ErrorMessage = _localization.Format(LocalizationKeys.TxDialogErrorPricePositive, PriceLabel);
            return;
        }

        if (!DecimalInputParser.TryParse(FeeText, out decimal fee, emptyAsZero: true) || fee < 0m)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorFeeNegative);
            return;
        }

        decimal tax = 0m;
        if (ShowsTax)
        {
            if (!DecimalInputParser.TryParse(TaxText, out tax, emptyAsZero: true) || tax < 0m)
            {
                ErrorMessage = _localization.GetString(LocalizationKeys.TxDialogErrorTaxNegative);
                return;
            }
        }

        string normalizedCurrency = string.IsNullOrWhiteSpace(Currency)
            ? "PLN"
            : Currency.Trim().ToUpperInvariant();

        decimal effectiveFx = 1m;
        if (!string.Equals(normalizedCurrency, "PLN", StringComparison.OrdinalIgnoreCase))
        {
            if (!DecimalInputParser.TryParse(ExchangeRateText, out effectiveFx) || effectiveFx <= 0m)
            {
                ErrorMessage = _localization.Format(LocalizationKeys.TxDialogErrorFxPositive, normalizedCurrency);
                return;
            }
        }

        var candidate = new InvestmentTransaction
        {
            Id = _editingId,
            Date = DateOnly.FromDateTime(Date.Value),
            Type = Type,
            Ticker = RequiresTickerAndAsset ? normalizedTicker : string.Empty,
            AssetClass = RequiresTickerAndAsset ? AssetClass : AssetClass.Cash,
            Quantity = ShowsQuantity ? quantity : 1m,
            UnitPrice = unitPrice,
            Currency = normalizedCurrency,
            ExchangeRateToPln = effectiveFx,
            Fee = fee,
            Tax = ShowsTax ? tax : 0m,
            Notes = Notes?.Trim() ?? string.Empty
        };

        if (!TryValidateEditedBuyTimeline(candidate, out string timelineError))
        {
            ErrorMessage = timelineError;
            return;
        }

        Result = candidate;

        CancelPendingAutoFx();
        ErrorMessage = string.Empty;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        CancelPendingAutoFx();
        Result = null;
        RequestClose?.Invoke(false);
    }

    public void Dispose()
    {
        CancelPendingAutoFx();
    }

    private decimal ResolveAvailableQuantityForSell(string normalizedTicker, DateOnly sellDate)
    {
        if (_existingTransactions is not null)
        {
            return ResolveChronologicalMaxSell(normalizedTicker, sellDate);
        }

        _heldQuantities.TryGetValue(normalizedTicker, out decimal held);

        if (_original is not null &&
            string.Equals(_original.Ticker, normalizedTicker, StringComparison.OrdinalIgnoreCase))
        {
            if (_original.Type == InvestmentTxType.Sell)
            {
                held += _original.Quantity;
            }
            else if (_original.Type == InvestmentTxType.Buy)
            {
                held = Math.Max(0m, held - _original.Quantity);
            }
        }

        return held;
    }

    private decimal ResolveChronologicalMaxSell(string normalizedTicker, DateOnly sellDate)
    {
        int candidateId = IsEditMode ? _editingId : int.MaxValue;
        int sellPriority = PortfolioCalculator.GetSameDayPriority(InvestmentTxType.Sell);

        var tickerTxs = _existingTransactions!
            .Where(t => (!IsEditMode || t.Id != _editingId) &&
                        string.Equals(t.Ticker?.Trim(), normalizedTicker, StringComparison.OrdinalIgnoreCase) &&
                        t.Type is InvestmentTxType.Buy or InvestmentTxType.Sell)
            .OrderBy(t => t.Date)
            .ThenBy(t => PortfolioCalculator.GetSameDayPriority(t.Type))
            .ThenBy(t => t.Id)
            .ToList();

        decimal runningQty = 0m;
        decimal? minBalanceFromSellPoint = null;
        bool passedSellPoint = false;

        foreach (var tx in tickerTxs)
        {
            int txPriority = PortfolioCalculator.GetSameDayPriority(tx.Type);
            if (!passedSellPoint &&
                (tx.Date > sellDate ||
                 (tx.Date == sellDate && (txPriority > sellPriority || (txPriority == sellPriority && tx.Id > candidateId)))))
            {
                passedSellPoint = true;
                minBalanceFromSellPoint = runningQty;
            }

            if (tx.Type == InvestmentTxType.Buy)
            {
                runningQty += tx.Quantity;
            }
            else if (tx.Type == InvestmentTxType.Sell)
            {
                runningQty -= tx.Quantity;
            }

            if (passedSellPoint)
            {
                minBalanceFromSellPoint = Math.Min(minBalanceFromSellPoint!.Value, runningQty);
            }
        }

        decimal maxSellable = minBalanceFromSellPoint ?? runningQty;
        return Math.Max(0m, maxSellable);
    }

    private bool TryValidateEditedBuyTimeline(InvestmentTransaction candidate, out string error)
    {
        error = string.Empty;
        if (_existingTransactions is null || _original is null || _original.Type != InvestmentTxType.Buy)
        {
            return true;
        }

        string originalTicker = _original.Ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(originalTicker))
        {
            return true;
        }

        var timeline = _existingTransactions
            .Where(t => t.Id != _editingId)
            .Append(candidate)
            .Where(t => string.Equals(t.Ticker?.Trim(), originalTicker, StringComparison.OrdinalIgnoreCase) &&
                        t.Type is InvestmentTxType.Buy or InvestmentTxType.Sell)
            .OrderBy(t => t.Date)
            .ThenBy(t => PortfolioCalculator.GetSameDayPriority(t.Type))
            .ThenBy(t => t.Id);

        decimal runningQty = 0m;
        foreach (var tx in timeline)
        {
            if (tx.Type == InvestmentTxType.Buy)
            {
                runningQty += tx.Quantity;
            }
            else if (tx.Type == InvestmentTxType.Sell)
            {
                if (tx.Quantity > runningQty)
                {
                    error = _localization.Format(
                        LocalizationKeys.TxDialogErrorOversell,
                        tx.Quantity,
                        originalTicker,
                        Math.Max(0m, runningQty));
                    return false;
                }

                runningQty -= tx.Quantity;
            }
        }

        return true;
    }
}
