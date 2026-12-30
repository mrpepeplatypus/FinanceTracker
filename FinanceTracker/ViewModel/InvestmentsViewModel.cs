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
using FinanceTracker.View.Behaviors;
using FinanceTracker.View.Charts;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel;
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

public sealed record PriceChartCountryItem(
    string CountryCode,
    string DisplayLabel,
    int AssetCount);

public sealed record PriceChartSeriesChip(
    string SeriesKey,
    string Label,
    string ColorHex,
    bool IsSelected,
    int BuyCount);

public sealed record SelectedBuyMarkerInfo(
    int TransactionId,
    string Ticker,
    DateOnly Date,
    string SummaryText);

public sealed record HoverSeriesPriceItem(
    string Label,
    string ColorHex,
    string FormattedPrice);

public sealed record RangeSeriesDeltaItem(
    string Label,
    string ColorHex,
    string StartPriceText,
    string EndPriceText,
    decimal ChangePln,
    decimal ChangePercent,
    bool IsPositive);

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

    private static readonly string[] PriceSeriesPalette =
    {
        "#2ECC71",
        "#3498DB",
        "#E67E22",
        "#9B59B6",
        "#00CEC9",
        "#E84393",
        "#1ABC9C",
        "#EF5350",
        "#A3CB38",
        "#74B9FF"
    };

    private const string AverageSeriesColorHex = "#F1C40F";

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
    private readonly IAssetPriceChartService _priceChartService;
    private readonly Func<DateOnly> _todayProvider;

    private List<InvestmentTransaction> _allTransactions = new();
    private List<MarketPriceHistoryEntry> _priceHistory = new();
    private Dictionary<string, MarketPriceEntry> _marketPrices = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, decimal> _fxRates = new(StringComparer.OrdinalIgnoreCase) { ["PLN"] = 1m };
    private Dictionary<string, PolishBondTermsEntry> _bondTerms = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _customEnabledSeriesKeys;
    private IReadOnlyList<DateOnly> _currentTimelineDates = Array.Empty<DateOnly>();
    private IReadOnlyList<AssetPriceSeriesModel> _currentVisiblePriceSeries = Array.Empty<AssetPriceSeriesModel>();
    private Dictionary<string, string> _currentSeriesColorLookup = new(StringComparer.OrdinalIgnoreCase);
    private int? _lastHoveredDateIndex;
    private PriceChartRangeRequest? _lastRangeRequest;
    private int _zoomStartIndex;
    private int _zoomEndIndex;
    private bool _userChosePriceFilter;
    private bool _suppressPriceChartRebuild;
    private bool _hasLoadedOnce;
    private DateTime? _lastMarketRefreshUtc;
    private Func<string>? _statusFormatter;

    public ObservableCollection<HoldingItem> Holdings { get; } = new();
    public ObservableCollection<InvestmentTransaction> LedgerTransactions { get; } = new();
    public ObservableCollection<AllocationLegendItem> AllocationLegend { get; } = new();
    public ObservableCollection<PriceChartCountryItem> AvailablePriceCountries { get; } = new();
    public ObservableCollection<PriceChartSeriesChip> PriceChartSeriesChips { get; } = new();
    public ObservableCollection<HoverSeriesPriceItem> HoveredSeriesPrices { get; } = new();
    public ObservableCollection<RangeSeriesDeltaItem> RangeMeasurementItems { get; } = new();

    public SolidColorPaint ChartTooltipBackground { get; } = new(SKColor.Parse("#1C1C1C"));
    public SolidColorPaint ChartTooltipText { get; } = new(SKColor.Parse("#E8E8E8"));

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
    private ISeries[] _assetPriceSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private Axis[] _assetPriceXAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private Axis[] _assetPriceYAxes = Array.Empty<Axis>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPriceFilterAllStocks))]
    [NotifyPropertyChangedFor(nameof(IsPriceFilterByCountry))]
    [NotifyPropertyChangedFor(nameof(IsPriceFilterBondsOnly))]
    [NotifyPropertyChangedFor(nameof(IsPriceFilterAverageAll))]
    [NotifyPropertyChangedFor(nameof(ShowPriceCountrySelector))]
    private AssetPriceFilterMode _priceChartFilterMode = AssetPriceFilterMode.AllStocks;

    [ObservableProperty]
    private PriceChartCountryItem? _selectedPriceCountry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoom1M))]
    [NotifyPropertyChangedFor(nameof(IsZoom3M))]
    [NotifyPropertyChangedFor(nameof(IsZoom6M))]
    [NotifyPropertyChangedFor(nameof(IsZoom1Y))]
    [NotifyPropertyChangedFor(nameof(IsZoomAll))]
    private PriceChartZoomPreset _priceChartZoomPreset = PriceChartZoomPreset.All;

    [ObservableProperty]
    private bool _hasPriceChartData;

    [ObservableProperty]
    private string _priceChartEmptyMessage = string.Empty;

    [ObservableProperty]
    private string _priceChartVisibleRangeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedBuyMarker))]
    private SelectedBuyMarkerInfo? _selectedBuyMarker;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHoveredPricePoint))]
    private string _hoveredDateText = string.Empty;

    [ObservableProperty]
    private bool _hasRangeMeasurement;

    [ObservableProperty]
    private bool _isRangeMeasurementPositive = true;

    [ObservableProperty]
    private string _rangeMeasurementHeaderText = string.Empty;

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
    public bool IsPriceFilterAllStocks => PriceChartFilterMode == AssetPriceFilterMode.AllStocks;
    public bool IsPriceFilterByCountry => PriceChartFilterMode == AssetPriceFilterMode.ByCountry;
    public bool IsPriceFilterBondsOnly => PriceChartFilterMode == AssetPriceFilterMode.BondsOnly;
    public bool IsPriceFilterAverageAll => PriceChartFilterMode == AssetPriceFilterMode.AverageAll;
    public bool ShowPriceCountrySelector => IsPriceFilterByCountry && AvailablePriceCountries.Count > 0;
    public bool HasPriceSeriesChips => PriceChartSeriesChips.Count > 0;
    public bool HasSelectedBuyMarker => SelectedBuyMarker is not null;
    public bool HasHoveredPricePoint => !string.IsNullOrEmpty(HoveredDateText) && HoveredSeriesPrices.Count > 0;
    public bool IsZoom1M => PriceChartZoomPreset == PriceChartZoomPreset.OneMonth;
    public bool IsZoom3M => PriceChartZoomPreset == PriceChartZoomPreset.ThreeMonths;
    public bool IsZoom6M => PriceChartZoomPreset == PriceChartZoomPreset.SixMonths;
    public bool IsZoom1Y => PriceChartZoomPreset == PriceChartZoomPreset.OneYear;
    public bool IsZoomAll => PriceChartZoomPreset == PriceChartZoomPreset.All;
    public bool CanZoomInPriceChart => HasPriceChartData && (_zoomEndIndex - _zoomStartIndex) > 1;
    public bool CanZoomOutPriceChart =>
        HasPriceChartData &&
        _currentTimelineDates.Count > 1 &&
        (_zoomStartIndex > 0 || _zoomEndIndex < _currentTimelineDates.Count - 1);
    public bool CanPanPriceChartLeft => HasPriceChartData && _zoomStartIndex > 0;
    public bool CanPanPriceChartRight =>
        HasPriceChartData &&
        _currentTimelineDates.Count > 1 &&
        _zoomEndIndex < _currentTimelineDates.Count - 1;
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
        IPolishBondCalculator? bondCalculator = null,
        IAssetPriceChartService? priceChartService = null,
        Func<DateOnly>? todayProvider = null)
    {
        _repository = repository;
        _calculator = calculator;
        _dialogService = dialogService;
        _marketDataService = marketDataService;
        _fxRateService = fxRateService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _bondCalculator = bondCalculator;
        _priceChartService = priceChartService ?? new AssetPriceChartService(bondCalculator);
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _priceChartEmptyMessage = _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyAll);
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
        RebuildAssetPriceChart(preserveZoomWindow: true);
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }

        RebuildAllocationChart();
        RebuildAssetPriceChart(preserveZoomWindow: true);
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

    partial void OnPriceChartFilterModeChanged(AssetPriceFilterMode value)
    {
        if (_suppressPriceChartRebuild)
        {
            return;
        }

        _customEnabledSeriesKeys = null;
        SelectedBuyMarker = null;
        RebuildAssetPriceChart(preserveZoomWindow: true);
    }

    partial void OnSelectedPriceCountryChanged(PriceChartCountryItem? value)
    {
        if (_suppressPriceChartRebuild || value is null)
        {
            return;
        }

        _customEnabledSeriesKeys = null;
        SelectedBuyMarker = null;
        RebuildAssetPriceChart(preserveZoomWindow: true);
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
        _priceHistory.Clear();
        _marketPrices.Clear();
        _fxRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["PLN"] = 1m };
        _bondTerms.Clear();
        _customEnabledSeriesKeys = null;
        _userChosePriceFilter = false;
        _lastMarketRefreshUtc = null;
        _hasLoadedOnce = true;
        _statusFormatter = null;
        SelectedHolding = null;
        SelectedTransaction = null;
        SelectedBuyMarker = null;
        ClearHoverPriceReadout();
        ClearRangeMeasurement();
        PriceChartZoomPreset = PriceChartZoomPreset.All;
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
                _priceHistory = (await _repository.GetAllMarketPriceHistoryAsync()).ToList();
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
            _priceHistory = (await _repository.GetAllMarketPriceHistoryAsync()).ToList();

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
            if (SelectedBuyMarker?.TransactionId == updated.Id)
            {
                SelectedBuyMarker = null;
            }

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
            if (SelectedBuyMarker?.TransactionId == target.Id)
            {
                SelectedBuyMarker = null;
            }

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
        RebuildAssetPriceChart(preserveZoomWindow: false);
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

        if (synced.Count > 0)
        {
            _priceHistory = (await _repository.GetAllMarketPriceHistoryAsync()).ToList();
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
            _priceHistory = (await _repository.GetAllMarketPriceHistoryAsync()).ToList();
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

    [RelayCommand]
    private void SetPriceChartFilter(AssetPriceFilterMode mode)
    {
        _userChosePriceFilter = true;
        _customEnabledSeriesKeys = null;
        SelectedBuyMarker = null;

        if (PriceChartFilterMode == mode)
        {
            RebuildAssetPriceChart(preserveZoomWindow: true);
            return;
        }

        PriceChartFilterMode = mode;
    }

    [RelayCommand]
    private void TogglePriceChartSeries(string? seriesKey)
    {
        if (string.IsNullOrWhiteSpace(seriesKey) || PriceChartSeriesChips.Count == 0)
        {
            return;
        }

        _customEnabledSeriesKeys ??= PriceChartSeriesChips
            .Where(c => c.IsSelected)
            .Select(c => c.SeriesKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (_customEnabledSeriesKeys.Contains(seriesKey))
        {
            if (_customEnabledSeriesKeys.Count <= 1)
            {
                return;
            }

            _customEnabledSeriesKeys.Remove(seriesKey);
        }
        else
        {
            _customEnabledSeriesKeys.Add(seriesKey);
        }

        SelectedBuyMarker = null;
        RebuildAssetPriceChart(preserveZoomWindow: true);
    }

    [RelayCommand]
    private void SetPriceChartZoomPreset(PriceChartZoomPreset preset)
    {
        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        PriceChartZoomPreset = preset;
        ApplyZoomPresetWindow(preset);
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void ZoomAtPoint(PriceChartZoomRequest? request)
    {
        if (request is null || !HasPriceChartData || _currentTimelineDates.Count <= 2 || request.Delta == 0)
        {
            return;
        }

        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        int maxIdx = _currentTimelineDates.Count - 1;
        int span = Math.Max(1, _zoomEndIndex - _zoomStartIndex);
        double anchor = Math.Clamp(request.AnchorRatio, 0.0, 1.0);

        if (request.Delta > 0)
        {
            if (span <= 1)
            {
                return;
            }

            int newSpan = Math.Max(1, (int)Math.Floor(span * 0.75));
            if (newSpan >= span)
            {
                newSpan = span - 1;
            }

            int trimTotal = span - newSpan;
            int trimLeft = (int)Math.Round(trimTotal * anchor);
            int trimRight = trimTotal - trimLeft;

            _zoomStartIndex = Math.Clamp(_zoomStartIndex + trimLeft, 0, maxIdx - 1);
            _zoomEndIndex = Math.Clamp(_zoomEndIndex - trimRight, _zoomStartIndex + 1, maxIdx);
            PriceChartZoomPreset = PriceChartZoomPreset.Custom;
            UpdatePriceChartAxesLimits();
            return;
        }

        if (_zoomStartIndex <= 0 && _zoomEndIndex >= maxIdx)
        {
            return;
        }

        int grow = Math.Max(2, (int)Math.Ceiling(span * 0.35));
        int growLeft = (int)Math.Round(grow * anchor);
        int growRight = grow - growLeft;

        int newStart = Math.Max(0, _zoomStartIndex - growLeft);
        int unusedLeft = growLeft - (_zoomStartIndex - newStart);
        int newEnd = Math.Min(maxIdx, _zoomEndIndex + growRight + unusedLeft);
        int unusedRight = (growRight + unusedLeft) - (newEnd - _zoomEndIndex);
        if (unusedRight > 0)
        {
            newStart = Math.Max(0, newStart - unusedRight);
        }

        _zoomStartIndex = newStart;
        _zoomEndIndex = newEnd;
        PriceChartZoomPreset = _zoomStartIndex == 0 && _zoomEndIndex == maxIdx
            ? PriceChartZoomPreset.All
            : PriceChartZoomPreset.Custom;
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void HoverDateIndex(int? dateIndex)
    {
        if (!dateIndex.HasValue || !HasPriceChartData || _currentTimelineDates.Count == 0)
        {
            ClearHoverPriceReadout();
            return;
        }

        int clampedIdx = Math.Clamp(dateIndex.Value, 0, _currentTimelineDates.Count - 1);
        _lastHoveredDateIndex = clampedIdx;
        HoveredDateText = _currentTimelineDates[clampedIdx].ToString("yyyy-MM-dd");

        HoveredSeriesPrices.Clear();
        foreach (var series in _currentVisiblePriceSeries)
        {
            decimal? price = ResolveSeriesPriceAtOrBefore(series, clampedIdx);
            if (!price.HasValue)
            {
                continue;
            }

            string colorHex = _currentSeriesColorLookup.GetValueOrDefault(series.SeriesKey, PriceSeriesPalette[0]);
            HoveredSeriesPrices.Add(new HoverSeriesPriceItem(
                FormatSeriesLabel(series),
                colorHex,
                _currency.FormatAmount(price.Value, _localization.CurrentCulture)));
        }

        OnPropertyChanged(nameof(HasHoveredPricePoint));
    }

    [RelayCommand]
    private void MeasureRange(PriceChartRangeRequest? request)
    {
        if (request is null || !HasPriceChartData || _currentTimelineDates.Count < 2)
        {
            ClearRangeMeasurement();
            return;
        }

        int maxIdx = _currentTimelineDates.Count - 1;
        int startIdx = Math.Clamp(Math.Min(request.StartDateIndex, request.EndDateIndex), 0, maxIdx);
        int endIdx = Math.Clamp(Math.Max(request.StartDateIndex, request.EndDateIndex), 0, maxIdx);

        if (startIdx >= endIdx)
        {
            ClearRangeMeasurement();
            return;
        }

        _lastRangeRequest = new PriceChartRangeRequest(startIdx, endIdx);
        DateOnly startDate = _currentTimelineDates[startIdx];
        DateOnly endDate = _currentTimelineDates[endIdx];
        int dayCount = Math.Max(1, endDate.DayNumber - startDate.DayNumber);

        RangeMeasurementItems.Clear();
        decimal pctSum = 0m;

        foreach (var series in _currentVisiblePriceSeries)
        {
            decimal? startPrice = ResolveSeriesPriceForRangeStart(series, startIdx, endIdx);
            decimal? endPrice = ResolveSeriesPriceAtOrBefore(series, endIdx);
            if (!startPrice.HasValue || !endPrice.HasValue)
            {
                continue;
            }

            decimal deltaPln = endPrice.Value - startPrice.Value;
            decimal deltaPct = startPrice.Value > 0m ? deltaPln / startPrice.Value : 0m;
            pctSum += deltaPct;

            string colorHex = _currentSeriesColorLookup.GetValueOrDefault(series.SeriesKey, PriceSeriesPalette[0]);
            RangeMeasurementItems.Add(new RangeSeriesDeltaItem(
                FormatSeriesLabel(series),
                colorHex,
                _currency.FormatAmount(startPrice.Value, _localization.CurrentCulture),
                _currency.FormatAmount(endPrice.Value, _localization.CurrentCulture),
                deltaPln,
                deltaPct,
                deltaPln >= 0m));
        }

        if (RangeMeasurementItems.Count == 0)
        {
            ClearRangeMeasurement();
            return;
        }

        RangeMeasurementHeaderText = _localization.Format(
            LocalizationKeys.InvestmentsPriceRangeHeader,
            startDate,
            endDate,
            dayCount);
        IsRangeMeasurementPositive = pctSum >= 0m;
        HasRangeMeasurement = true;
        SelectedBuyMarker = null;
    }

    [RelayCommand]
    private void ClearRangeMeasurement()
    {
        _lastRangeRequest = null;
        RangeMeasurementItems.Clear();
        RangeMeasurementHeaderText = string.Empty;
        HasRangeMeasurement = false;
        IsRangeMeasurementPositive = true;
    }

    private void ClearHoverPriceReadout()
    {
        _lastHoveredDateIndex = null;
        HoveredSeriesPrices.Clear();
        HoveredDateText = string.Empty;
        OnPropertyChanged(nameof(HasHoveredPricePoint));
    }

    private static decimal? ResolveSeriesPriceAtOrBefore(AssetPriceSeriesModel series, int targetDateIndex)
    {
        var points = series.Points;
        if (points.Count == 0 || points[0].DateIndex > targetDateIndex)
        {
            return null;
        }

        int lo = 0;
        int hi = points.Count - 1;
        int match = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (points[mid].DateIndex <= targetDateIndex)
            {
                match = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return match >= 0 ? points[match].PricePln : null;
    }

    private static decimal? ResolveSeriesPriceForRangeStart(
        AssetPriceSeriesModel series,
        int startDateIndex,
        int endDateIndex)
    {
        decimal? atOrBefore = ResolveSeriesPriceAtOrBefore(series, startDateIndex);
        if (atOrBefore.HasValue)
        {
            return atOrBefore;
        }

        foreach (var pt in series.Points)
        {
            if (pt.DateIndex >= startDateIndex && pt.DateIndex <= endDateIndex)
            {
                return pt.PricePln;
            }
        }

        return null;
    }

    [RelayCommand]
    private void ZoomInPriceChart()
    {
        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        SyncZoomIndicesFromLiveAxis();
        if (_currentTimelineDates.Count <= 2)
        {
            return;
        }

        int span = _zoomEndIndex - _zoomStartIndex;
        if (span <= 1)
        {
            return;
        }

        int newSpan = Math.Max(1, (int)Math.Floor(span * 0.65));
        int trimTotal = span - newSpan;
        int trimRight = trimTotal / 5;
        int trimLeft = trimTotal - trimRight;

        _zoomStartIndex = Math.Clamp(_zoomStartIndex + trimLeft, 0, _currentTimelineDates.Count - 2);
        _zoomEndIndex = Math.Clamp(_zoomEndIndex - trimRight, _zoomStartIndex + 1, _currentTimelineDates.Count - 1);
        PriceChartZoomPreset = PriceChartZoomPreset.Custom;
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void ZoomOutPriceChart()
    {
        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        SyncZoomIndicesFromLiveAxis();
        int maxIdx = _currentTimelineDates.Count - 1;
        if (maxIdx <= 0 || (_zoomStartIndex <= 0 && _zoomEndIndex >= maxIdx))
        {
            return;
        }

        int span = Math.Max(1, _zoomEndIndex - _zoomStartIndex);
        int grow = Math.Max(2, (int)Math.Ceiling(span * 0.55));
        int growLeft = (grow * 3) / 4;
        int growRight = grow - growLeft;

        int newStart = Math.Max(0, _zoomStartIndex - growLeft);
        int unusedLeft = growLeft - (_zoomStartIndex - newStart);
        int newEnd = Math.Min(maxIdx, _zoomEndIndex + growRight + unusedLeft);
        int unusedRight = (growRight + unusedLeft) - (newEnd - _zoomEndIndex);
        if (unusedRight > 0)
        {
            newStart = Math.Max(0, newStart - unusedRight);
        }

        _zoomStartIndex = newStart;
        _zoomEndIndex = newEnd;
        PriceChartZoomPreset = _zoomStartIndex == 0 && _zoomEndIndex == maxIdx
            ? PriceChartZoomPreset.All
            : PriceChartZoomPreset.Custom;
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void PanPriceChartLeft()
    {
        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        SyncZoomIndicesFromLiveAxis();
        if (_zoomStartIndex <= 0)
        {
            return;
        }

        int span = Math.Max(1, _zoomEndIndex - _zoomStartIndex);
        int step = Math.Min(_zoomStartIndex, Math.Max(1, span / 3));
        _zoomStartIndex -= step;
        _zoomEndIndex -= step;
        PriceChartZoomPreset = PriceChartZoomPreset.Custom;
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void PanPriceChartRight()
    {
        ClearRangeMeasurement();
        ClearHoverPriceReadout();
        SyncZoomIndicesFromLiveAxis();
        int maxIdx = _currentTimelineDates.Count - 1;
        if (_zoomEndIndex >= maxIdx)
        {
            return;
        }

        int span = Math.Max(1, _zoomEndIndex - _zoomStartIndex);
        int step = Math.Min(maxIdx - _zoomEndIndex, Math.Max(1, span / 3));
        _zoomStartIndex += step;
        _zoomEndIndex += step;
        PriceChartZoomPreset = PriceChartZoomPreset.Custom;
        UpdatePriceChartAxesLimits();
    }

    [RelayCommand]
    private void ResetPriceChartZoom() =>
        SetPriceChartZoomPreset(PriceChartZoomPreset.All);

    [RelayCommand]
    private void InspectChartPoints(object? parameter)
    {
        BuyMarkerChartPoint? matched = ExtractBuyMarkerPoint(parameter);
        if (matched is null)
        {
            return;
        }

        ClearRangeMeasurement();
        string formattedTotal = _currency.FormatAmount(matched.TotalCostPln, _localization.CurrentCulture);
        string summary = _localization.Format(
            LocalizationKeys.InvestmentsPriceBuySelectedSummary,
            matched.Date,
            matched.Quantity,
            matched.Ticker,
            matched.BuyUnitPrice,
            matched.TxCurrency,
            formattedTotal);

        SelectedBuyMarker = new SelectedBuyMarkerInfo(
            matched.TransactionId,
            matched.Ticker,
            matched.Date,
            summary);
    }

    [RelayCommand]
    private async Task EditSelectedBuyMarkerAsync()
    {
        if (SelectedBuyMarker is null || IsBusy)
        {
            return;
        }

        var target = _allTransactions.FirstOrDefault(t => t.Id == SelectedBuyMarker.TransactionId);
        if (target is not null)
        {
            await EditTransactionAsync(target);
        }
    }

    [RelayCommand]
    private void DismissSelectedBuyMarker() => SelectedBuyMarker = null;

    private static BuyMarkerChartPoint? ExtractBuyMarkerPoint(object? parameter)
    {
        if (parameter is BuyMarkerChartPoint direct)
        {
            return direct;
        }

        if (parameter is ChartPoint singlePoint && singlePoint.Context.DataSource is BuyMarkerChartPoint fromSingle)
        {
            return fromSingle;
        }

        if (parameter is System.Collections.IEnumerable enumerable)
        {
            foreach (object? item in enumerable)
            {
                if (item is BuyMarkerChartPoint marker)
                {
                    return marker;
                }

                if (item is ChartPoint cp && cp.Context.DataSource is BuyMarkerChartPoint cpMarker)
                {
                    return cpMarker;
                }
            }
        }

        return null;
    }

    private void RebuildAssetPriceChart(bool preserveZoomWindow)
    {
        AutoAdjustDefaultPriceFilterIfNeeded();

        DateOnly? previousStartDate = preserveZoomWindow &&
                                      _currentTimelineDates.Count > 0 &&
                                      _zoomStartIndex >= 0 &&
                                      _zoomStartIndex < _currentTimelineDates.Count
            ? _currentTimelineDates[_zoomStartIndex]
            : null;
        DateOnly? previousEndDate = preserveZoomWindow &&
                                    _currentTimelineDates.Count > 0 &&
                                    _zoomEndIndex >= 0 &&
                                    _zoomEndIndex < _currentTimelineDates.Count
            ? _currentTimelineDates[_zoomEndIndex]
            : null;

        AssetPriceChartSnapshot snapshot = _priceChartService.BuildSnapshot(
            _allTransactions,
            _priceHistory,
            _marketPrices,
            _fxRates,
            _bondTerms,
            PriceChartFilterMode,
            SelectedPriceCountry?.CountryCode,
            _customEnabledSeriesKeys,
            _todayProvider());

        SyncAvailableCountries(snapshot.AvailableCountries, snapshot.EffectiveCountryCode);

        var colorBySeriesKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int colorCursor = 0;
        foreach (var candidate in snapshot.CandidateSeries)
        {
            colorBySeriesKey[candidate.SeriesKey] = candidate.IsAverageSeries
                ? AverageSeriesColorHex
                : PriceSeriesPalette[colorCursor++ % PriceSeriesPalette.Length];
        }

        _currentSeriesColorLookup = colorBySeriesKey;
        var visibleKeys = snapshot.VisibleSeries
            .Select(s => s.SeriesKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        PriceChartSeriesChips.Clear();
        foreach (var candidate in snapshot.CandidateSeries)
        {
            PriceChartSeriesChips.Add(new PriceChartSeriesChip(
                candidate.SeriesKey,
                FormatSeriesLabel(candidate),
                colorBySeriesKey[candidate.SeriesKey],
                visibleKeys.Contains(candidate.SeriesKey),
                candidate.BuyMarkers.Count));
        }

        OnPropertyChanged(nameof(HasPriceSeriesChips));
        OnPropertyChanged(nameof(ShowPriceCountrySelector));

        _currentTimelineDates = snapshot.TimelineDates;
        _currentVisiblePriceSeries = snapshot.VisibleSeries;

        if (!snapshot.HasPortfolioAssets || snapshot.VisibleSeries.Count == 0 || snapshot.TimelineDates.Count == 0)
        {
            HasPriceChartData = false;
            AssetPriceSeries = Array.Empty<ISeries>();
            AssetPriceXAxes = Array.Empty<Axis>();
            AssetPriceYAxes = Array.Empty<Axis>();
            _zoomStartIndex = 0;
            _zoomEndIndex = 0;
            ClearHoverPriceReadout();
            ClearRangeMeasurement();
            PriceChartVisibleRangeText = string.Empty;
            PriceChartEmptyMessage = ResolvePriceChartEmptyMessage(snapshot.HasPortfolioAssets);
            NotifyZoomCommandsAndFlags();
            return;
        }

        HasPriceChartData = true;
        PriceChartEmptyMessage = string.Empty;

        DateOnly[] datesSnapshot = _currentTimelineDates.ToArray();
        var lineSeriesList = new List<ISeries>(snapshot.VisibleSeries.Count * 2);
        var buyMarkerSeriesList = new List<ISeries>(snapshot.VisibleSeries.Count);
        bool singleVisibleLine = snapshot.VisibleSeries.Count == 1;

        foreach (var seriesModel in snapshot.VisibleSeries)
        {
            string label = FormatSeriesLabel(seriesModel);
            string colorHex = colorBySeriesKey.GetValueOrDefault(seriesModel.SeriesKey, PriceSeriesPalette[0]);
            SKColor skColor = ChartColorHelper.ParseOrDefault(colorHex, PriceSeriesPalette[0]);

            var linePoints = seriesModel.Points
                .Select(p => new ObservablePoint(p.DateIndex, (double)p.PricePln))
                .ToArray();

            lineSeriesList.Add(new LineSeries<ObservablePoint>
            {
                Name = label,
                Values = linePoints,
                LineSmoothness = 0.14,
                Stroke = new SolidColorPaint(skColor, seriesModel.IsAverageSeries ? 2.8f : 2.2f),
                Fill = singleVisibleLine
                    ? new SolidColorPaint(new SKColor(skColor.Red, skColor.Green, skColor.Blue, 38))
                    : null,
                GeometrySize = 0,
                YToolTipLabelFormatter = point =>
                {
                    int idx = (int)Math.Round(point.Coordinate.SecondaryValue);
                    string dateTag = idx >= 0 && idx < datesSnapshot.Length
                        ? $"[{datesSnapshot[idx]:yyyy-MM-dd}] "
                        : string.Empty;
                    string priceText = _currency.FormatAmount(
                        ChartColorHelper.SafeToDecimal(point.Coordinate.PrimaryValue),
                        _localization.CurrentCulture);
                    return $"{dateTag}{label}: {priceText}";
                }
            });

            if (seriesModel.BuyMarkers.Count > 0)
            {
                BuyMarkerChartPoint[] markerPoints = BuildBuyMarkerPoints(
                    seriesModel.BuyMarkers,
                    seriesModel.IsAverageSeries);
                buyMarkerSeriesList.Add(new ScatterSeries<BuyMarkerChartPoint, PlusBadgeGeometry>
                {
                    Name = $"{label} (+)",
                    Values = markerPoints,
                    GeometrySize = 18,
                    Fill = new SolidColorPaint(SKColor.Parse("#142618")),
                    Stroke = new SolidColorPaint(skColor, 2f) { StrokeCap = SKStrokeCap.Round },
                    YToolTipLabelFormatter = point => point.Model is BuyMarkerChartPoint bm ? bm.TooltipText : string.Empty
                });
            }
        }

        lineSeriesList.AddRange(buyMarkerSeriesList);
        AssetPriceSeries = lineSeriesList.ToArray();

        AssetPriceXAxes = new[]
        {
            new Axis
            {
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#A0A0A0")),
                TextSize = 11,
                MinStep = 1,
                SeparatorsPaint = null,
                Labeler = value => FormatTimelineAxisDate(value, datesSnapshot)
            }
        };

        AssetPriceYAxes = new[]
        {
            new Axis
            {
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#888888")),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2A2A2A"), 1),
                Labeler = FormatPriceChartYAxis
            }
        };

        if (preserveZoomWindow &&
            PriceChartZoomPreset == PriceChartZoomPreset.Custom &&
            previousStartDate.HasValue &&
            previousEndDate.HasValue)
        {
            _zoomStartIndex = FindNearestDateIndex(previousStartDate.Value);
            _zoomEndIndex = Math.Max(
                Math.Min(_currentTimelineDates.Count - 1, _zoomStartIndex + 1),
                FindNearestDateIndex(previousEndDate.Value));
        }
        else
        {
            PriceChartZoomPreset effectivePreset = PriceChartZoomPreset == PriceChartZoomPreset.Custom
                ? PriceChartZoomPreset.All
                : PriceChartZoomPreset;
            ApplyZoomPresetWindow(effectivePreset);
        }

        UpdatePriceChartAxesLimits();

        if (preserveZoomWindow && _lastRangeRequest is not null)
        {
            MeasureRange(_lastRangeRequest);
        }
        else
        {
            ClearRangeMeasurement();
        }

        if (_lastHoveredDateIndex.HasValue)
        {
            HoverDateIndex(_lastHoveredDateIndex.Value);
        }
    }

    private void AutoAdjustDefaultPriceFilterIfNeeded()
    {
        if (_userChosePriceFilter || _allTransactions.Count == 0)
        {
            return;
        }

        bool hasStocksOrEtfs = _allTransactions.Any(t =>
            t.Type == InvestmentTxType.Buy &&
            !IsPolishBondTicker(t.Ticker) &&
            t.AssetClass is AssetClass.Stock or AssetClass.Etf);

        if (hasStocksOrEtfs)
        {
            return;
        }

        bool hasBonds = _allTransactions.Any(t =>
            t.Type == InvestmentTxType.Buy &&
            (t.AssetClass == AssetClass.Bond || IsPolishBondTicker(t.Ticker)));

        AssetPriceFilterMode fallbackMode = hasBonds
            ? AssetPriceFilterMode.BondsOnly
            : AssetPriceFilterMode.AverageAll;

        if (PriceChartFilterMode != fallbackMode)
        {
            _suppressPriceChartRebuild = true;
            try
            {
                PriceChartFilterMode = fallbackMode;
            }
            finally
            {
                _suppressPriceChartRebuild = false;
            }
        }
    }

    private void SyncAvailableCountries(
        IReadOnlyList<AssetCountryOption> countries,
        string? effectiveCountryCode)
    {
        bool previousSuppress = _suppressPriceChartRebuild;
        _suppressPriceChartRebuild = true;
        try
        {
            AvailablePriceCountries.Clear();
            foreach (var c in countries)
            {
                string display = $"{FormatCountryName(c.CountryCode)} ({c.AssetCount})";
                AvailablePriceCountries.Add(new PriceChartCountryItem(c.CountryCode, display, c.AssetCount));
            }

            SelectedPriceCountry = effectiveCountryCode is null
                ? null
                : AvailablePriceCountries.FirstOrDefault(c =>
                    string.Equals(c.CountryCode, effectiveCountryCode, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressPriceChartRebuild = previousSuppress;
        }
    }

    private BuyMarkerChartPoint[] BuildBuyMarkerPoints(
        IReadOnlyList<AssetBuyMarker> markers,
        bool isAverageSeries)
    {
        // Collapse same-day buys across different tickers on the Average line so '+' badges never stack on identical coordinates.
        IEnumerable<IGrouping<string, AssetBuyMarker>> groups = isAverageSeries
            ? markers.GroupBy(m => m.DateIndex.ToString())
            : markers.GroupBy(m => $"{m.DateIndex}:{m.Ticker}", StringComparer.OrdinalIgnoreCase);

        return groups
            .Select(g =>
            {
                AssetBuyMarker last = g.Last();
                int count = g.Count();
                decimal totalQty = g.Sum(x => x.Quantity);
                decimal totalCostPln = g.Sum(x => x.TotalCostPln);
                string formattedTotal = _currency.FormatAmount(totalCostPln, _localization.CurrentCulture);
                string tickerSummary = string.Join(
                    ", ",
                    g.Select(x => x.Ticker).Distinct(StringComparer.OrdinalIgnoreCase));

                string tooltip = count == 1
                    ? _localization.Format(
                        LocalizationKeys.InvestmentsPriceBuyTooltipSingle,
                        last.Quantity,
                        last.Ticker,
                        last.BuyUnitPrice,
                        last.TxCurrency,
                        formattedTotal)
                    : _localization.Format(
                        LocalizationKeys.InvestmentsPriceBuyTooltipMulti,
                        count,
                        totalQty,
                        tickerSummary,
                        formattedTotal);

                decimal weightedBuyPrice = totalQty > 0m
                    ? g.Sum(x => x.Quantity * x.BuyUnitPrice) / totalQty
                    : last.BuyUnitPrice;

                return new BuyMarkerChartPoint(
                    last.DateIndex,
                    (double)last.ChartLinePricePln,
                    last.TransactionId,
                    tickerSummary,
                    last.Date,
                    totalQty,
                    weightedBuyPrice,
                    last.TxCurrency,
                    totalCostPln,
                    count,
                    tooltip);
            })
            .ToArray();
    }

    private void ApplyZoomPresetWindow(PriceChartZoomPreset preset)
    {
        if (_currentTimelineDates.Count == 0)
        {
            _zoomStartIndex = 0;
            _zoomEndIndex = 0;
            return;
        }

        int lastIdx = _currentTimelineDates.Count - 1;
        if (preset is PriceChartZoomPreset.All or PriceChartZoomPreset.Custom || lastIdx <= 1)
        {
            _zoomStartIndex = 0;
            _zoomEndIndex = lastIdx;
            return;
        }

        DateOnly endDate = _currentTimelineDates[lastIdx];
        DateOnly cutoff = preset switch
        {
            PriceChartZoomPreset.OneMonth => endDate.AddMonths(-1),
            PriceChartZoomPreset.ThreeMonths => endDate.AddMonths(-3),
            PriceChartZoomPreset.SixMonths => endDate.AddMonths(-6),
            PriceChartZoomPreset.OneYear => endDate.AddYears(-1),
            _ => _currentTimelineDates[0]
        };

        int startIdx = FindNearestDateIndexOnOrAfter(cutoff);
        if (startIdx >= lastIdx)
        {
            startIdx = Math.Max(0, lastIdx - 1);
        }

        _zoomStartIndex = startIdx;
        _zoomEndIndex = lastIdx;
    }

    private void SyncZoomIndicesFromLiveAxis()
    {
        if (AssetPriceXAxes.Length == 0 || _currentTimelineDates.Count <= 1)
        {
            return;
        }

        int maxIdx = _currentTimelineDates.Count - 1;
        Axis xAxis = AssetPriceXAxes[0];
        if (xAxis.MinLimit.HasValue && !double.IsNaN(xAxis.MinLimit.Value))
        {
            _zoomStartIndex = Math.Clamp((int)Math.Round(xAxis.MinLimit.Value + 0.35), 0, maxIdx - 1);
        }

        if (xAxis.MaxLimit.HasValue && !double.IsNaN(xAxis.MaxLimit.Value))
        {
            _zoomEndIndex = Math.Clamp((int)Math.Round(xAxis.MaxLimit.Value - 0.35), _zoomStartIndex + 1, maxIdx);
        }
    }

    private void UpdatePriceChartAxesLimits()
    {
        if (!HasPriceChartData || _currentTimelineDates.Count == 0 || AssetPriceXAxes.Length == 0 || AssetPriceYAxes.Length == 0)
        {
            PriceChartVisibleRangeText = string.Empty;
            NotifyZoomCommandsAndFlags();
            return;
        }

        int maxIdx = _currentTimelineDates.Count - 1;
        _zoomStartIndex = Math.Clamp(_zoomStartIndex, 0, maxIdx);
        _zoomEndIndex = Math.Clamp(_zoomEndIndex, _zoomStartIndex, maxIdx);

        Axis xAxis = AssetPriceXAxes[0];
        xAxis.MinLimit = _zoomStartIndex - 0.35;
        xAxis.MaxLimit = Math.Max(_zoomStartIndex + 0.65, _zoomEndIndex + 0.35);

        decimal minPrice = decimal.MaxValue;
        decimal maxPrice = decimal.MinValue;
        foreach (var series in _currentVisiblePriceSeries)
        {
            foreach (var pt in series.Points)
            {
                if (pt.DateIndex >= _zoomStartIndex && pt.DateIndex <= _zoomEndIndex)
                {
                    if (pt.PricePln < minPrice)
                    {
                        minPrice = pt.PricePln;
                    }

                    if (pt.PricePln > maxPrice)
                    {
                        maxPrice = pt.PricePln;
                    }
                }
            }
        }

        Axis yAxis = AssetPriceYAxes[0];
        if (minPrice <= maxPrice && minPrice != decimal.MaxValue)
        {
            double lo = (double)minPrice;
            double hi = (double)maxPrice;
            double range = hi - lo;
            double pad = range > 0.0001
                ? range * 0.12
                : Math.Max(1.0, hi * 0.05);

            yAxis.MinLimit = Math.Max(0d, lo - pad);
            yAxis.MaxLimit = hi + pad;
        }
        else
        {
            yAxis.MinLimit = 0d;
            yAxis.MaxLimit = null;
        }

        DateOnly startDate = _currentTimelineDates[_zoomStartIndex];
        DateOnly endDate = _currentTimelineDates[_zoomEndIndex];
        PriceChartVisibleRangeText = startDate == endDate
            ? startDate.ToString("yyyy-MM-dd")
            : $"{startDate:yyyy-MM-dd} - {endDate:yyyy-MM-dd}";

        NotifyZoomCommandsAndFlags();
    }

    private void NotifyZoomCommandsAndFlags()
    {
        OnPropertyChanged(nameof(CanZoomInPriceChart));
        OnPropertyChanged(nameof(CanZoomOutPriceChart));
        OnPropertyChanged(nameof(CanPanPriceChartLeft));
        OnPropertyChanged(nameof(CanPanPriceChartRight));
    }

    private int FindNearestDateIndex(DateOnly target)
    {
        int idx = FindNearestDateIndexOnOrAfter(target);
        if (idx <= 0)
        {
            return 0;
        }

        int diffAfter = Math.Abs(_currentTimelineDates[idx].DayNumber - target.DayNumber);
        int diffBefore = Math.Abs(target.DayNumber - _currentTimelineDates[idx - 1].DayNumber);
        return diffBefore <= diffAfter ? idx - 1 : idx;
    }

    private int FindNearestDateIndexOnOrAfter(DateOnly cutoff)
    {
        int lo = 0;
        int hi = _currentTimelineDates.Count - 1;
        int ans = hi;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (_currentTimelineDates[mid] >= cutoff)
            {
                ans = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        return Math.Max(0, ans);
    }

    private string FormatTimelineAxisDate(double axisValue, DateOnly[] dates)
    {
        if (dates.Length == 0 || double.IsNaN(axisValue) || double.IsInfinity(axisValue))
        {
            return string.Empty;
        }

        int idx = (int)Math.Round(axisValue);
        if (idx < 0 || idx >= dates.Length || Math.Abs(axisValue - idx) > 0.35)
        {
            return string.Empty;
        }

        DateOnly d = dates[idx];
        int visibleStart = Math.Clamp(_zoomStartIndex, 0, dates.Length - 1);
        int visibleEnd = Math.Clamp(_zoomEndIndex, visibleStart, dates.Length - 1);
        int visibleDays = dates[visibleEnd].DayNumber - dates[visibleStart].DayNumber;

        if (visibleDays <= 95)
        {
            return $"{d.Day:00} {_localization.GetAbbreviatedMonthName(d.Month)}";
        }

        if (dates[visibleStart].Year == dates[visibleEnd].Year)
        {
            return $"{d.Day:00} {_localization.GetAbbreviatedMonthName(d.Month)}";
        }

        return $"{_localization.GetAbbreviatedMonthName(d.Month)} '{d.Year % 100:00}";
    }

    private string FormatPriceChartYAxis(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return string.Empty;
        }

        if (Math.Abs(value) >= 10_000d)
        {
            return _currency.FormatCompactAmount(value, _localization.CurrentCulture);
        }

        double visibleSpan = 100d;
        if (AssetPriceYAxes.Length > 0 &&
            AssetPriceYAxes[0] is { MinLimit: double yMin, MaxLimit: double yMax })
        {
            visibleSpan = yMax - yMin;
        }

        string format = visibleSpan < 25d ? "N2" : "N0";
        return _currency.FormatAmount(ChartColorHelper.SafeToDecimal(value), _localization.CurrentCulture, format);
    }

    private string FormatSeriesLabel(AssetPriceSeriesModel series) =>
        series.IsAverageSeries
            ? _localization.GetString(LocalizationKeys.InvestmentsPriceAverageSeries)
            : series.Ticker;

    private string ResolvePriceChartEmptyMessage(bool hasPortfolioAssets)
    {
        if (!hasPortfolioAssets)
        {
            return _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyAll);
        }

        return PriceChartFilterMode switch
        {
            AssetPriceFilterMode.AllStocks => _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyStocks),
            AssetPriceFilterMode.BondsOnly => _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyBonds),
            AssetPriceFilterMode.ByCountry => _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyCountry),
            _ => _localization.GetString(LocalizationKeys.InvestmentsPriceEmptyAll)
        };
    }

    private string FormatCountryName(string countryCode)
    {
        string key = countryCode.ToUpperInvariant() switch
        {
            "PL" => LocalizationKeys.CountryPoland,
            "US" => LocalizationKeys.CountryUnitedStates,
            "DE" => LocalizationKeys.CountryGermany,
            "UK" => LocalizationKeys.CountryUnitedKingdom,
            "FR" => LocalizationKeys.CountryFrance,
            "NL" => LocalizationKeys.CountryNetherlands,
            "CH" => LocalizationKeys.CountrySwitzerland,
            "IT" => LocalizationKeys.CountryItaly,
            "ES" => LocalizationKeys.CountrySpain,
            "CA" => LocalizationKeys.CountryCanada,
            "JP" => LocalizationKeys.CountryJapan,
            "AU" => LocalizationKeys.CountryAustralia,
            "HK" => LocalizationKeys.CountryHongKong,
            "SE" => LocalizationKeys.CountrySweden,
            "NO" => LocalizationKeys.CountryNorway,
            "DK" => LocalizationKeys.CountryDenmark,
            "FI" => LocalizationKeys.CountryFinland,
            "AT" => LocalizationKeys.CountryAustria,
            "BE" => LocalizationKeys.CountryBelgium,
            "PT" => LocalizationKeys.CountryPortugal,
            "EU" => LocalizationKeys.CountryEurozone,
            _ => LocalizationKeys.CountryGlobal
        };

        return _localization.GetString(key);
    }
}
