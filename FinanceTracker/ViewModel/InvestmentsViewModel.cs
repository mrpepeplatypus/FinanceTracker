using System.Collections.ObjectModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace FinanceTracker.ViewModel;

public enum AllocationGroupingMode
{
    AssetClass,
    Ticker,
    Currency
}

public sealed record AllocationLegendItem(
    string Label,
    decimal ValuePln,
    decimal WeightPercent,
    string ColorHex);

public partial class InvestmentsViewModel : ObservableObject
{
    private static readonly string[] ChartPalette =
    {
        "#2ECC71",
        "#3498DB",
        "#1ABC9C",
        "#F1C40F",
        "#E67E22",
        "#9B59B6",
        "#E84393",
        "#00CEC9",
        "#E74C3C",
        "#7F8C8D"
    };

    private static readonly Dictionary<AssetClass, string> AssetClassColors = new()
    {
        [AssetClass.Etf] = "#2ECC71",
        [AssetClass.Stock] = "#3498DB",
        [AssetClass.Bond] = "#1ABC9C",
        [AssetClass.Crypto] = "#E67E22",
        [AssetClass.Cash] = "#F1C40F"
    };

    private static readonly TimeSpan AutoRefreshCooldown = TimeSpan.FromMinutes(5);

    private readonly IInvestmentRepository _repository;
    private readonly IPortfolioCalculator _calculator;
    private readonly IDialogService _dialogService;
    private readonly IMarketDataService? _marketDataService;
    private readonly IFxRateService? _fxRateService;
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private readonly IPolishBondCalculator? _bondCalculator;

    private List<InvestmentTransaction> _allTransactions = new();
    private Dictionary<string, MarketPriceEntry> _marketPrices = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, decimal> _fxRates = new(StringComparer.OrdinalIgnoreCase) { ["PLN"] = 1m };
    private Dictionary<string, PolishBondTermsEntry> _bondTerms = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasLoadedOnce;
    private DateTime? _lastMarketRefreshUtc;
    private Func<string>? _statusFormatter;

    public ObservableCollection<HoldingItem> Holdings { get; } = new();
    public ObservableCollection<InvestmentTransaction> LedgerTransactions { get; } = new();
    public ObservableCollection<AllocationLegendItem> AllocationLegend { get; } = new();

    public IReadOnlyList<string> LedgerTypeFilters { get; } =
        new[] { "All" }.Concat(Enum.GetNames<InvestmentTxType>()).ToList();

    [ObservableProperty]
    private decimal _totalPortfolioValuePln;

    [ObservableProperty]
    private decimal _holdingsMarketValuePln;

    [ObservableProperty]
    private decimal _costBasisPln;

    [ObservableProperty]
    private decimal _netDepositedCapitalPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnrealizedProfit))]
    private decimal _unrealizedProfitLossPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRealizedProfit))]
    private decimal _realizedProfitLossPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProfit))]
    private decimal _totalProfitLossPln;

    [ObservableProperty]
    private decimal _totalProfitLossPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCashNegative))]
    private decimal _availableCashPln;

    [ObservableProperty]
    private decimal _totalDividendsAndInterestPln;

    [ObservableProperty]
    private ISeries[] _allocationSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLedgerTabSelected))]
    private bool _isHoldingsTabSelected = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupedByAssetClass))]
    [NotifyPropertyChangedFor(nameof(IsGroupedByTicker))]
    [NotifyPropertyChangedFor(nameof(IsGroupedByCurrency))]
    private AllocationGroupingMode _allocationGrouping = AllocationGroupingMode.AssetClass;

    [ObservableProperty]
    private string _selectedLedgerFilter = "All";

    [ObservableProperty]
    private string _ledgerSearchQuery = string.Empty;

    [ObservableProperty]
    private HoldingItem? _selectedHolding;

    [ObservableProperty]
    private InvestmentTransaction? _selectedTransaction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTriggerRefresh))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RefreshButtonLabel))]
    [NotifyPropertyChangedFor(nameof(CanTriggerRefresh))]
    private bool _isRefreshingMarketData;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public bool IsProfit => TotalProfitLossPln >= 0m;
    public bool IsUnrealizedProfit => UnrealizedProfitLossPln >= 0m;
    public bool IsRealizedProfit => RealizedProfitLossPln >= 0m;
    public bool IsCashNegative => AvailableCashPln < 0m;
    public bool IsLedgerTabSelected => !IsHoldingsTabSelected;
    public bool HasHoldings => Holdings.Count > 0;
    public bool HasTransactions => LedgerTransactions.Count > 0;
    public bool HasAllocation => AllocationLegend.Count > 0;
    public bool IsGroupedByAssetClass => AllocationGrouping == AllocationGroupingMode.AssetClass;
    public bool IsGroupedByTicker => AllocationGrouping == AllocationGroupingMode.Ticker;
    public bool IsGroupedByCurrency => AllocationGrouping == AllocationGroupingMode.Currency;
    public bool CanRefreshMarketData =>
        _marketDataService is not null || _fxRateService is not null || _bondCalculator is not null;
    public bool CanTriggerRefresh => CanRefreshMarketData && !IsRefreshingMarketData && !IsBusy;
    public string RefreshButtonLabel => _localization.GetString(
        IsRefreshingMarketData
            ? LocalizationKeys.InvestmentsRefreshing
            : LocalizationKeys.InvestmentsRefreshPrices);

    public InvestmentsViewModel(
        IInvestmentRepository repository,
        IPortfolioCalculator calculator,
        IDialogService dialogService,
        IMarketDataService? marketDataService = null,
        IFxRateService? fxRateService = null,
        ILocalizationService? localization = null,
        ICurrencyService? currency = null,
        IPolishBondCalculator? bondCalculator = null)
    {
        _repository = repository;
        _calculator = calculator;
        _dialogService = dialogService;
        _marketDataService = marketDataService;
        _fxRateService = fxRateService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _bondCalculator = bondCalculator;
        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(RefreshButtonLabel));
        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }

        RebuildAllocationChart();
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }

        RebuildAllocationChart();
    }

    private void SetStatus(Func<string> formatter)
    {
        _statusFormatter = formatter;
        StatusMessage = formatter();
    }

    partial void OnAllocationGroupingChanged(AllocationGroupingMode value)
    {
        RebuildAllocationChart();
    }

    partial void OnSelectedLedgerFilterChanged(string value)
    {
        RefreshFilteredLedger();
    }

    partial void OnLedgerSearchQueryChanged(string value)
    {
        RefreshFilteredLedger();
    }

    public void ClearInMemoryData()
    {
        _allTransactions.Clear();
        _marketPrices.Clear();
        _fxRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["PLN"] = 1m };
        _bondTerms.Clear();
        _lastMarketRefreshUtc = null;
        _hasLoadedOnce = true;
        _statusFormatter = null;
        SelectedHolding = null;
        SelectedTransaction = null;
        SelectedLedgerFilter = "All";
        LedgerSearchQuery = string.Empty;
        StatusMessage = string.Empty;
        RecalculatePortfolio();
    }

    [RelayCommand]
    public async Task EnsureLoadedAsync()
    {
        if (!_hasLoadedOnce && !IsBusy)
        {
            await LoadAsync();
        }

        if (_hasLoadedOnce && CanRefreshMarketData && ShouldAutoRefresh())
        {
            await RefreshMarketDataAsync();
        }
    }

    [RelayCommand]
    public async Task RefreshMarketDataAsync()
    {
        if (IsBusy || IsRefreshingMarketData || !CanRefreshMarketData)
        {
            return;
        }

        IsRefreshingMarketData = true;
        SetStatus(() => _localization.GetString(LocalizationKeys.InvestmentsStatusFetching));
        try
        {
            bool anySuccess = false;
            bool fxUpdated = false;
            bool fxNetworkFailed = false;
            IReadOnlyDictionary<string, decimal>? latestNbpRates = null;

            if (_fxRateService is not null)
            {
                try
                {
                    latestNbpRates = await _fxRateService.GetLatestRatesToPlnAsync();
                    fxUpdated = await ApplyFetchedFxRatesAsync(latestNbpRates);
                    anySuccess |= fxUpdated;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    fxNetworkFailed = true;
                }
            }

            int fetchedPrices = 0;
            int expectedAutoPrices = 0;
            int skippedManual = 0;
            int accruedBonds = 0;
            var missingTickers = new List<string>();
            bool quoteNetworkFailed = false;

            if (Holdings.Count > 0)
            {
                var tickersToFetch = new List<string>();
                foreach (string ticker in Holdings.Select(h => h.Ticker).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (_marketPrices.TryGetValue(ticker, out var existing) && existing.IsManualOverride)
                    {
                        skippedManual++;
                        continue;
                    }

                    if (IsPolishBondTicker(ticker))
                    {
                        accruedBonds++;
                        continue;
                    }

                    if (_marketDataService is not null)
                    {
                        tickersToFetch.Add(ticker);
                    }
                }

                expectedAutoPrices = tickersToFetch.Count;

                if (_marketDataService is not null && tickersToFetch.Count > 0)
                {
                    using var throttle = new SemaphoreSlim(4);
                    var quoteTasks = tickersToFetch.Select(async ticker =>
                    {
                        await throttle.WaitAsync();
                        try
                        {
                            var quote = await _marketDataService.GetQuoteAsync(ticker);
                            return (Ticker: ticker, Quote: quote, Failed: false);
                        }
                        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                        {
                            return (Ticker: ticker, Quote: (MarketQuote?)null, Failed: true);
                        }
                        finally
                        {
                            throttle.Release();
                        }
                    });

                    var results = await Task.WhenAll(quoteTasks);
                    var batchPrices = new List<MarketPriceEntry>(results.Length);
                    var batchHistory = new List<MarketPriceHistoryEntry>(results.Length);
                    var quoteCurrencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var item in results)
                    {
                        if (_marketPrices.TryGetValue(item.Ticker, out var currentEntry) && currentEntry.IsManualOverride)
                        {
                            skippedManual++;
                            expectedAutoPrices = Math.Max(0, expectedAutoPrices - 1);
                            continue;
                        }

                        if (item.Failed)
                        {
                            quoteNetworkFailed = true;
                            continue;
                        }

                        if (item.Quote is null)
                        {
                            missingTickers.Add(item.Ticker);
                            continue;
                        }

                        var entry = new MarketPriceEntry
                        {
                            Ticker = item.Ticker,
                            Price = item.Quote.Price,
                            Currency = item.Quote.Currency,
                            UpdatedAtUtc = item.Quote.QuotedAtUtc,
                            IsManualOverride = false
                        };

                        batchPrices.Add(entry);
                        batchHistory.Add(new MarketPriceHistoryEntry
                        {
                            Ticker = item.Ticker,
                            PriceDate = DateOnly.FromDateTime(item.Quote.QuotedAtUtc),
                            ClosePrice = item.Quote.Price,
                            Currency = item.Quote.Currency
                        });
                        _marketPrices[item.Ticker] = entry;
                        quoteCurrencies.Add(entry.Currency);
                        fetchedPrices++;
                        anySuccess = true;
                    }

                    if (batchPrices.Count > 0)
                    {
                        await _repository.UpsertMarketPricesAsync(batchPrices);
                        await _repository.UpsertMarketPriceHistoryAsync(batchHistory);
                    }

                    foreach (string quoteCurrency in quoteCurrencies)
                    {
                        await EnsureQuoteCurrencyFxAsync(quoteCurrency, latestNbpRates);
                    }
                }
            }

            if (_marketDataService is not null && _allTransactions.Count > 0)
            {
                var syncedHistory = await MarketPriceHistorySynchronizer.SyncMissingHistoryAsync(
                    _repository,
                    _marketDataService,
                    _bondCalculator,
                    _allTransactions,
                    DateOnly.FromDateTime(DateTime.UtcNow));

                foreach (string histCurrency in syncedHistory.Select(h => h.Currency).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    await EnsureQuoteCurrencyFxAsync(histCurrency, latestNbpRates);
                }

                if (syncedHistory.Count > 0)
                {
                    anySuccess = true;
                }
            }

            if (anySuccess || accruedBonds > 0)
            {
                _lastMarketRefreshUtc = DateTime.UtcNow;
                RecalculatePortfolio();
            }

            var missingSnapshot = missingTickers.ToList();
            string timestamp = DateTime.Now.ToString("HH:mm");
            SetStatus(() => BuildRefreshStatusMessage(
                fetchedPrices,
                expectedAutoPrices,
                skippedManual,
                accruedBonds,
                missingSnapshot,
                fxUpdated,
                quoteNetworkFailed,
                fxNetworkFailed,
                anySuccess,
                timestamp));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusRefreshFailed, message));
        }
        finally
        {
            IsRefreshingMarketData = false;
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.InitializeAsync();

            _allTransactions = (await _repository.GetAllTransactionsAsync()).ToList();
            _marketPrices = new Dictionary<string, MarketPriceEntry>(
                await _repository.GetAllMarketPricesAsync(),
                StringComparer.OrdinalIgnoreCase);
            _fxRates = new Dictionary<string, decimal>(
                await _repository.GetAllFxRatesAsync(),
                StringComparer.OrdinalIgnoreCase);
            _bondTerms = new Dictionary<string, PolishBondTermsEntry>(
                await _repository.GetAllPolishBondTermsAsync(),
                StringComparer.OrdinalIgnoreCase);

            _hasLoadedOnce = true;
            RecalculatePortfolio();
            int count = _allTransactions.Count;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusEntriesLoaded, count));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusLoadFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddTransactionAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var outcome = await _dialogService.ShowInvestmentTransactionDialogAsync(
            null,
            GetKnownTickers(),
            _fxRates,
            GetHeldQuantities(),
            _allTransactions,
            _bondTerms);

        if (outcome is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await _repository.AddTransactionAsync(outcome.Transaction);
            _allTransactions.Add(saved);
            SortTransactionsInPlace();
            await PersistBondTermsIfApplicableAsync(saved, outcome.BondTerms);
            await SeedFxRateIfMissingAsync(saved);
            if (saved.Type == InvestmentTxType.Buy && !string.IsNullOrEmpty(saved.Ticker) && !IsPolishBondTicker(saved.Ticker))
            {
                await TryFetchLiveQuoteForTickerAsync(saved.Ticker);
                await SyncHistoricalPricesForTickerAsync(saved.Ticker);
            }

            await EnsureQuoteCurrencyFxAsync(saved.Currency, null);
            RecalculatePortfolio();
            var savedType = saved.Type;
            string savedTicker = saved.Ticker;
            SetStatus(() => _localization.Format(
                LocalizationKeys.InvestmentsStatusAdded,
                _localization.FormatTransactionType(savedType),
                string.IsNullOrEmpty(savedTicker)
                    ? _localization.GetString(LocalizationKeys.InvestmentsStatusCashEntry)
                    : savedTicker));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusAddFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EditTransactionAsync(InvestmentTransaction? transaction)
    {
        if (IsBusy)
        {
            return;
        }

        var target = transaction ?? SelectedTransaction;
        if (target is null)
        {
            return;
        }

        var outcome = await _dialogService.ShowInvestmentTransactionDialogAsync(
            target,
            GetKnownTickers(),
            _fxRates,
            GetHeldQuantities(),
            _allTransactions,
            _bondTerms);

        if (outcome is null)
        {
            return;
        }

        var updated = outcome.Transaction;

        IsBusy = true;
        try
        {
            await _repository.UpdateTransactionAsync(updated);
            int idx = _allTransactions.FindIndex(t => t.Id == updated.Id);
            if (idx >= 0)
            {
                _allTransactions[idx] = updated;
                SortTransactionsInPlace();
            }

            await PersistBondTermsIfApplicableAsync(updated, outcome.BondTerms);
            await SeedFxRateIfMissingAsync(updated);
            if (updated.Type == InvestmentTxType.Buy &&
                !string.IsNullOrEmpty(updated.Ticker) &&
                !IsPolishBondTicker(updated.Ticker))
            {
                if (!_marketPrices.ContainsKey(updated.Ticker))
                {
                    await TryFetchLiveQuoteForTickerAsync(updated.Ticker);
                }

                await SyncHistoricalPricesForTickerAsync(updated.Ticker);
            }

            await EnsureQuoteCurrencyFxAsync(updated.Currency, null);
            RecalculatePortfolio();
            int updatedId = updated.Id;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusUpdatedTx, updatedId));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusUpdateFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteTransactionAsync(InvestmentTransaction? transaction)
    {
        if (IsBusy)
        {
            return;
        }

        var target = transaction ?? SelectedTransaction;
        if (target is null)
        {
            return;
        }

        string FormatDeleteLabel()
        {
            string typeLabel = _localization.FormatTransactionType(target.Type);
            if (string.IsNullOrEmpty(target.Ticker))
            {
                return $"{typeLabel} ({_currency.FormatAmount(target.TotalPln, _localization.CurrentCulture)})";
            }

            return target.Type is InvestmentTxType.Buy or InvestmentTxType.Sell
                ? $"{typeLabel} {target.Ticker} ({target.Quantity.ToString("0.####", _localization.CurrentCulture)})"
                : $"{typeLabel} {target.Ticker} ({_currency.FormatAmount(target.TotalPln, _localization.CurrentCulture)})";
        }

        string confirmTitle = _localization.GetString(LocalizationKeys.InvestmentsDeleteConfirmTitle);
        string confirmMessage = _localization.Format(LocalizationKeys.InvestmentsDeleteConfirmMessage, FormatDeleteLabel());
        if (!_dialogService.Confirm(confirmTitle, confirmMessage))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.DeleteTransactionAsync(target.Id);
            _allTransactions.RemoveAll(t => t.Id == target.Id);
            RecalculatePortfolio();
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusDeleted, FormatDeleteLabel()));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusDeleteFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpdatePriceAsync(HoldingItem? holding)
    {
        if (IsBusy)
        {
            return;
        }

        var target = holding ?? SelectedHolding;
        if (target is null)
        {
            return;
        }

        bool hasCached = _marketPrices.TryGetValue(target.Ticker, out var cached);
        bool hasManualOverride = hasCached && cached!.IsManualOverride;
        decimal initialPrice = hasCached ? cached!.Price : target.CurrentPricePln;
        string initialCurrency = hasCached ? cached!.Currency : "PLN";

        var dialogResult = await _dialogService.ShowPriceOverrideDialogAsync(
            target.Ticker,
            initialPrice,
            initialCurrency,
            hasManualOverride);

        if (dialogResult is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (dialogResult.ClearOverride)
            {
                await _repository.DeleteMarketPriceAsync(target.Ticker);
                _marketPrices.Remove(target.Ticker);
                bool isPolishBond = IsPolishBondTicker(target.Ticker);
                bool fetchedLive = !isPolishBond && await TryFetchLiveQuoteForTickerAsync(target.Ticker);
                RecalculatePortfolio();
                string targetTicker = target.Ticker;
                SetStatus(() => _localization.Format(
                    isPolishBond
                        ? LocalizationKeys.InvestmentsStatusSwitchedBondAccrual
                        : fetchedLive
                            ? LocalizationKeys.InvestmentsStatusSwitchedLive
                            : LocalizationKeys.InvestmentsStatusResetLastTrade,
                    targetTicker));
            }
            else if (dialogResult.UpdatedPrice is not null)
            {
                await _repository.UpsertMarketPriceAsync(dialogResult.UpdatedPrice);
                _marketPrices[dialogResult.UpdatedPrice.Ticker] = dialogResult.UpdatedPrice;
                await EnsureQuoteCurrencyFxAsync(dialogResult.UpdatedPrice.Currency, null);
                RecalculatePortfolio();
                var updatedPrice = dialogResult.UpdatedPrice;
                SetStatus(() => _localization.Format(
                    LocalizationKeys.InvestmentsStatusUpdatedPrice,
                    updatedPrice.Ticker,
                    updatedPrice.Price,
                    updatedPrice.Currency));
            }
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.InvestmentsStatusUpdatePriceFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectHoldingsTab() => IsHoldingsTabSelected = true;

    [RelayCommand]
    private void SelectLedgerTab() => IsHoldingsTabSelected = false;

    [RelayCommand]
    private void SetAllocationGrouping(AllocationGroupingMode mode) => AllocationGrouping = mode;

    public void RecalculatePortfolio()
    {
        PortfolioSnapshot snapshot = _calculator.Calculate(_allTransactions, _marketPrices, _fxRates, _bondTerms);
        PortfolioSummary summary = snapshot.Summary;

        TotalPortfolioValuePln = summary.TotalPortfolioValuePln;
        HoldingsMarketValuePln = summary.HoldingsMarketValuePln;
        CostBasisPln = summary.CostBasisPln;
        NetDepositedCapitalPln = summary.NetDepositedCapitalPln;
        UnrealizedProfitLossPln = summary.UnrealizedProfitLossPln;
        RealizedProfitLossPln = summary.RealizedProfitLossPln;
        TotalProfitLossPln = summary.TotalProfitLossPln;
        TotalProfitLossPercent = summary.TotalProfitLossPercent;
        AvailableCashPln = summary.AvailableCashPln;
        TotalDividendsAndInterestPln = summary.TotalDividendsAndInterestPln;

        Holdings.Clear();
        foreach (var holding in snapshot.Holdings)
        {
            Holdings.Add(holding);
        }

        OnPropertyChanged(nameof(HasHoldings));

        RefreshFilteredLedger();
        RebuildAllocationChart();
    }

    private bool ShouldAutoRefresh() =>
        _lastMarketRefreshUtc is null ||
        DateTime.UtcNow - _lastMarketRefreshUtc.Value >= AutoRefreshCooldown;

    private async Task<bool> ApplyFetchedFxRatesAsync(IReadOnlyDictionary<string, decimal> latestRates)
    {
        var entries = new List<FxRateEntry>(latestRates.Count);
        DateTime now = DateTime.UtcNow;
        foreach (var pair in latestRates)
        {
            string currency = pair.Key.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(currency) ||
                string.Equals(currency, "PLN", StringComparison.OrdinalIgnoreCase) ||
                pair.Value <= 0m)
            {
                continue;
            }

            entries.Add(new FxRateEntry
            {
                Currency = currency,
                RateToPln = pair.Value,
                UpdatedAtUtc = now
            });
        }

        if (entries.Count == 0)
        {
            return false;
        }

        await _repository.UpsertFxRatesAsync(entries);
        foreach (var entry in entries)
        {
            _fxRates[entry.Currency] = entry.RateToPln;
        }

        return true;
    }

    private async Task EnsureQuoteCurrencyFxAsync(
        string currency,
        IReadOnlyDictionary<string, decimal>? latestNbpRates)
    {
        if (string.Equals(currency, "PLN", StringComparison.OrdinalIgnoreCase) || _fxRates.ContainsKey(currency))
        {
            return;
        }

        decimal? rate = null;
        if (latestNbpRates is not null && latestNbpRates.TryGetValue(currency, out decimal fromTable) && fromTable > 0m)
        {
            rate = fromTable;
        }
        else if (_fxRateService is not null)
        {
            try
            {
                rate = await _fxRateService.GetRateToPlnAsync(currency, DateOnly.FromDateTime(DateTime.UtcNow));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return;
            }
        }

        if (rate is > 0m)
        {
            var fxEntry = new FxRateEntry
            {
                Currency = currency.Trim().ToUpperInvariant(),
                RateToPln = rate.Value,
                UpdatedAtUtc = DateTime.UtcNow
            };
            await _repository.UpsertFxRateAsync(fxEntry);
            _fxRates[fxEntry.Currency] = rate.Value;
        }
    }

    private bool IsPolishBondTicker(string? ticker) =>
        _bondCalculator is not null && _bondCalculator.IsPolishTreasuryBond(ticker);

    private async Task PersistBondTermsIfApplicableAsync(
        InvestmentTransaction tx,
        PolishBondTermsEntry? explicitTerms)
    {
        if (explicitTerms is not null && !string.IsNullOrWhiteSpace(explicitTerms.Ticker))
        {
            await _repository.UpsertPolishBondTermsAsync(explicitTerms);
            _bondTerms[explicitTerms.Ticker.Trim().ToUpperInvariant()] = explicitTerms;
            return;
        }

        if (_bondCalculator is not null &&
            tx.Type == InvestmentTxType.Buy &&
            _bondCalculator.TryParseTicker(tx.Ticker, out ParsedPolishBond? parsedBond) &&
            parsedBond is not null &&
            !_bondTerms.ContainsKey(parsedBond.Ticker))
        {
            PolishBondTermsEntry defaults = _bondCalculator.GetDefaultTerms(parsedBond, tx.Date);
            await _repository.UpsertPolishBondTermsAsync(defaults);
            _bondTerms[parsedBond.Ticker] = defaults;
        }
    }

    private async Task SyncHistoricalPricesForTickerAsync(string ticker)
    {
        if (_marketDataService is null || string.IsNullOrWhiteSpace(ticker))
        {
            return;
        }

        var synced = await MarketPriceHistorySynchronizer.SyncMissingHistoryAsync(
            _repository,
            _marketDataService,
            _bondCalculator,
            _allTransactions,
            DateOnly.FromDateTime(DateTime.UtcNow),
            new[] { ticker });

        foreach (string currency in synced.Select(s => s.Currency).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await EnsureQuoteCurrencyFxAsync(currency, null);
        }
    }

    private async Task<bool> TryFetchLiveQuoteForTickerAsync(string ticker)
    {
        if (_marketDataService is null || string.IsNullOrWhiteSpace(ticker))
        {
            return false;
        }

        string normalized = ticker.Trim().ToUpperInvariant();
        if (IsPolishBondTicker(normalized))
        {
            return false;
        }

        if (_marketPrices.TryGetValue(normalized, out var existing) && existing.IsManualOverride)
        {
            return false;
        }

        try
        {
            MarketQuote? quote = await _marketDataService.GetQuoteAsync(normalized);
            if (quote is null)
            {
                return false;
            }

            var entry = new MarketPriceEntry
            {
                Ticker = normalized,
                Price = quote.Price,
                Currency = quote.Currency,
                UpdatedAtUtc = quote.QuotedAtUtc,
                IsManualOverride = false
            };

            await _repository.UpsertMarketPriceAsync(entry);
            await _repository.UpsertMarketPriceHistoryAsync(new[]
            {
                new MarketPriceHistoryEntry
                {
                    Ticker = normalized,
                    PriceDate = DateOnly.FromDateTime(quote.QuotedAtUtc),
                    ClosePrice = quote.Price,
                    Currency = quote.Currency
                }
            });
            _marketPrices[normalized] = entry;
            await EnsureQuoteCurrencyFxAsync(entry.Currency, null);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private string BuildRefreshStatusMessage(
        int fetchedPrices,
        int expectedAutoPrices,
        int skippedManual,
        int accruedBonds,
        List<string> missingTickers,
        bool fxUpdated,
        bool quoteNetworkFailed,
        bool fxNetworkFailed,
        bool anySuccess,
        string timestamp)
    {
        if (!anySuccess)
        {
            if (missingTickers.Count > 0 && !quoteNetworkFailed)
            {
                return _localization.Format(LocalizationKeys.InvestmentsStatusNoLiveQuotes, string.Join(", ", missingTickers));
            }

            if (expectedAutoPrices == 0 && (skippedManual > 0 || accruedBonds > 0) && !quoteNetworkFailed)
            {
                var localParts = new List<string>();
                if (accruedBonds > 0)
                {
                    localParts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusBondsAccrued, accruedBonds));
                }

                if (skippedManual > 0)
                {
                    localParts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusManualKept, skippedManual));
                }

                localParts.Add(timestamp);
                return string.Join(" • ", localParts);
            }

            return _localization.GetString(LocalizationKeys.InvestmentsStatusOfflineCached);
        }

        var parts = new List<string>();
        if (expectedAutoPrices > 0)
        {
            parts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusPricesCount, fetchedPrices, expectedAutoPrices));
        }

        if (accruedBonds > 0)
        {
            parts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusBondsAccrued, accruedBonds));
        }

        if (fxUpdated)
        {
            parts.Add(_localization.GetString(LocalizationKeys.InvestmentsStatusNbpUpdated));
        }

        if (skippedManual > 0)
        {
            parts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusManualKept, skippedManual));
        }

        if (missingTickers.Count > 0)
        {
            parts.Add(_localization.Format(LocalizationKeys.InvestmentsStatusNotFound, string.Join(", ", missingTickers)));
        }

        parts.Add(timestamp);
        return string.Join(" • ", parts);
    }

    private async Task SeedFxRateIfMissingAsync(InvestmentTransaction tx)
    {
        if (string.Equals(tx.Currency, "PLN", StringComparison.OrdinalIgnoreCase) || tx.ExchangeRateToPln <= 0m)
        {
            return;
        }

        if (!_fxRates.ContainsKey(tx.Currency))
        {
            var entry = new FxRateEntry
            {
                Currency = tx.Currency,
                RateToPln = tx.ExchangeRateToPln,
                UpdatedAtUtc = DateTime.UtcNow
            };
            await _repository.UpsertFxRateAsync(entry);
            _fxRates[tx.Currency] = tx.ExchangeRateToPln;
        }
    }

    private List<string> GetKnownTickers() =>
        _allTransactions
            .Select(t => t.Ticker)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private Dictionary<string, decimal> GetHeldQuantities() =>
        Holdings.ToDictionary(h => h.Ticker, h => h.Quantity, StringComparer.OrdinalIgnoreCase);

    private void SortTransactionsInPlace()
    {
        _allTransactions.Sort(static (a, b) =>
        {
            int dateCmp = b.Date.CompareTo(a.Date);
            return dateCmp != 0 ? dateCmp : b.Id.CompareTo(a.Id);
        });
    }

    private void RefreshFilteredLedger()
    {
        IEnumerable<InvestmentTransaction> query = _allTransactions;

        if (!string.Equals(SelectedLedgerFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<InvestmentTxType>(SelectedLedgerFilter, out var filterType))
        {
            query = query.Where(t => t.Type == filterType);
        }

        if (!string.IsNullOrWhiteSpace(LedgerSearchQuery))
        {
            string term = LedgerSearchQuery.Trim();
            query = query.Where(t =>
                t.Ticker.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                t.Notes.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                t.Currency.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        LedgerTransactions.Clear();
        foreach (var tx in query)
        {
            LedgerTransactions.Add(tx);
        }

        OnPropertyChanged(nameof(HasTransactions));
    }

    private void RebuildAllocationChart()
    {
        var slices = new List<(string Label, decimal ValuePln, string ColorHex)>();

        switch (AllocationGrouping)
        {
            case AllocationGroupingMode.AssetClass:
                var byClass = Holdings
                    .GroupBy(h => h.AssetClass)
                    .Select(g => (Class: g.Key, Value: g.Sum(x => x.MarketValuePln)))
                    .Where(x => x.Value > 0m)
                    .ToList();

                if (AvailableCashPln > 0m)
                {
                    int cashIdx = byClass.FindIndex(x => x.Class == AssetClass.Cash);
                    if (cashIdx >= 0)
                    {
                        byClass[cashIdx] = (AssetClass.Cash, byClass[cashIdx].Value + AvailableCashPln);
                    }
                    else
                    {
                        byClass.Add((AssetClass.Cash, AvailableCashPln));
                    }
                }

                foreach (var item in byClass.OrderByDescending(x => x.Value))
                {
                    string hex = AssetClassColors.GetValueOrDefault(item.Class, ChartPalette[0]);
                    slices.Add((FormatAssetClass(item.Class), item.Value, hex));
                }
                break;

            case AllocationGroupingMode.Ticker:
                int tickerColorIdx = 0;
                foreach (var holding in Holdings.Where(h => h.MarketValuePln > 0m).OrderByDescending(h => h.MarketValuePln))
                {
                    string hex = ChartPalette[tickerColorIdx++ % ChartPalette.Length];
                    slices.Add((holding.Ticker, holding.MarketValuePln, hex));
                }

                if (AvailableCashPln > 0m)
                {
                    slices.Add((
                        _localization.Format(LocalizationKeys.InvestmentsCashPlnSlice, _currency.Code),
                        AvailableCashPln,
                        AssetClassColors[AssetClass.Cash]));
                }
                break;

            case AllocationGroupingMode.Currency:
                var byCurrency = Holdings
                    .GroupBy(h => h.Currency, StringComparer.OrdinalIgnoreCase)
                    .Select(g => (Currency: g.Key.ToUpperInvariant(), Value: g.Sum(x => x.MarketValuePln)))
                    .Where(x => x.Value > 0m)
                    .ToList();

                if (AvailableCashPln > 0m)
                {
                    string cashCode = _currency.Code;
                    int cashIdx = byCurrency.FindIndex(x => string.Equals(x.Currency, cashCode, StringComparison.OrdinalIgnoreCase));
                    if (cashIdx >= 0)
                    {
                        byCurrency[cashIdx] = (cashCode, byCurrency[cashIdx].Value + AvailableCashPln);
                    }
                    else
                    {
                        byCurrency.Add((cashCode, AvailableCashPln));
                    }
                }

                int currColorIdx = 0;
                foreach (var item in byCurrency.OrderByDescending(x => x.Value))
                {
                    string hex = ChartPalette[currColorIdx++ % ChartPalette.Length];
                    slices.Add((item.Currency, item.Value, hex));
                }
                break;
        }

        decimal totalSliceValue = slices.Sum(s => s.ValuePln);

        AllocationLegend.Clear();
        var seriesList = new List<ISeries>(slices.Count);

        foreach (var slice in slices)
        {
            decimal weight = totalSliceValue > 0m ? slice.ValuePln / totalSliceValue : 0m;
            AllocationLegend.Add(new AllocationLegendItem(slice.Label, slice.ValuePln, weight, slice.ColorHex));

            // LiveCharts2 requires double; keep all portfolio math in decimal up to this boundary.
            seriesList.Add(new PieSeries<double>
            {
                Name = slice.Label,
                Values = new[] { (double)slice.ValuePln },
                InnerRadius = 56,
                HoverPushout = 6,
                Fill = new SolidColorPaint(ChartColorHelper.ParseOrDefault(slice.ColorHex, ChartPalette[0])),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2),
                ToolTipLabelFormatter = point => _currency.FormatAmount(ChartColorHelper.SafeToDecimal(point.Coordinate.PrimaryValue), _localization.CurrentCulture)
            });
        }

        AllocationSeries = seriesList.ToArray();
        OnPropertyChanged(nameof(HasAllocation));
    }

    private string FormatAssetClass(AssetClass assetClass) =>
        _localization.FormatAssetClass(assetClass, plural: true);
}
