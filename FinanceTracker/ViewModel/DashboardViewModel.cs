using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace FinanceTracker.ViewModel;

public partial class DashboardViewModel : ObservableObject
{
    private const int TopRankingLimit = 5;

    private readonly ICashFlowRepository _cashFlowRepository;
    private readonly IInvestmentRepository _investmentRepository;
    private readonly IOverviewAnalyticsService _analyticsService;
    private readonly ILocalizationService _localization;
    private readonly Func<DateOnly> _todayProvider;

    private IReadOnlyList<CashFlowItem> _cachedCashFlow = Array.Empty<CashFlowItem>();
    private IReadOnlyList<InvestmentTransaction> _cachedTransactions = Array.Empty<InvestmentTransaction>();
    private IReadOnlyDictionary<string, MarketPriceEntry> _cachedMarketPrices =
        new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, decimal> _cachedFxRates =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

    private OverviewSnapshot? _currentSnapshot;

    public ObservableCollection<CategoryRankingItem> TopSpendings { get; } = new();
    public ObservableCollection<CategoryRankingItem> TopIncomes { get; } = new();

    public SolidColorPaint ChartTooltipBackground { get; } = new(SKColor.Parse("#1C1C1C"));
    public SolidColorPaint ChartTooltipText { get; } = new(SKColor.Parse("#E8E8E8"));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonthPeriodSelected))]
    [NotifyPropertyChangedFor(nameof(IsSixMonthsPeriodSelected))]
    [NotifyPropertyChangedFor(nameof(IsYtdPeriodSelected))]
    [NotifyPropertyChangedFor(nameof(IsOneYearPeriodSelected))]
    [NotifyPropertyChangedFor(nameof(IsAllTimePeriodSelected))]
    private OverviewPeriod _selectedPeriod = OverviewPeriod.Month;

    [ObservableProperty]
    private int _selectedChartYear;

    [ObservableProperty]
    private string _periodRangeDisplay = string.Empty;

    [ObservableProperty]
    private decimal _totalIncomePln;

    [ObservableProperty]
    private decimal _totalSpendingPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBalancePositive))]
    private decimal _netBalancePln;

    [ObservableProperty]
    private decimal _savingsRatePercent;

    [ObservableProperty]
    private bool _hasIncomeForSavingsRate;

    [ObservableProperty]
    private string _netBalanceSubtext = string.Empty;

    [ObservableProperty]
    private string _incomeSubtext = string.Empty;

    [ObservableProperty]
    private string _spendingSubtext = string.Empty;

    [ObservableProperty]
    private string _investmentsKpiSubtext = string.Empty;

    [ObservableProperty]
    private decimal _chartYearTotalIncomePln;

    [ObservableProperty]
    private decimal _chartYearTotalSpendingPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChartYearBalancePositive))]
    private decimal _chartYearNetBalancePln;

    [ObservableProperty]
    private bool _hasMonthlyChartData;

    [ObservableProperty]
    private ISeries[] _monthlyCashFlowSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private Axis[] _monthlyXAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private Axis[] _monthlyYAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private decimal _currentPortfolioValuePln;

    [ObservableProperty]
    private decimal _holdingsMarketValuePln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCashNegative))]
    private decimal _availableCashPln;

    [ObservableProperty]
    private decimal _investmentStartValuePln;

    [ObservableProperty]
    private decimal _investmentEndValuePln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvestmentGrowthPositive))]
    [NotifyPropertyChangedFor(nameof(IsInvestmentsKpiPositive))]
    private decimal _investmentWalletGrowthPln;

    [ObservableProperty]
    private decimal _investmentWalletGrowthPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvestmentsKpiPositive))]
    private bool _hasInvestmentWalletGrowthPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvestmentPeriodProfit))]
    [NotifyPropertyChangedFor(nameof(IsInvestmentsKpiPositive))]
    private decimal _investmentPeriodProfitLossPln;

    [ObservableProperty]
    private decimal _investmentPeriodReturnPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvestmentTotalProfit))]
    private decimal _investmentTotalProfitLossPln;

    [ObservableProperty]
    private decimal _investmentTotalProfitLossPercent;

    [ObservableProperty]
    private decimal _investmentPeriodContributionsPln;

    [ObservableProperty]
    private decimal _investmentPeriodDividendsPln;

    [ObservableProperty]
    private int _investmentPeriodTxCount;

    [ObservableProperty]
    private bool _hasInvestments;

    [ObservableProperty]
    private bool _hasWalletGrowthChart;

    [ObservableProperty]
    private string _investmentStartSubtext = string.Empty;

    [ObservableProperty]
    private string _investmentTxCountSubtext = string.Empty;

    [ObservableProperty]
    private ISeries[] _walletGrowthSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private Axis[] _walletGrowthXAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private Axis[] _walletGrowthYAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool IsMonthPeriodSelected => SelectedPeriod == OverviewPeriod.Month;
    public bool IsSixMonthsPeriodSelected => SelectedPeriod == OverviewPeriod.SixMonths;
    public bool IsYtdPeriodSelected => SelectedPeriod == OverviewPeriod.YearToDate;
    public bool IsOneYearPeriodSelected => SelectedPeriod == OverviewPeriod.OneYear;
    public bool IsAllTimePeriodSelected => SelectedPeriod == OverviewPeriod.AllTime;

    public bool IsBalancePositive => NetBalancePln >= 0m;
    public bool IsChartYearBalancePositive => ChartYearNetBalancePln >= 0m;
    public bool IsInvestmentGrowthPositive => InvestmentWalletGrowthPln >= 0m;
    public bool IsInvestmentPeriodProfit => InvestmentPeriodProfitLossPln >= 0m;
    public bool IsInvestmentsKpiPositive => HasInvestmentWalletGrowthPercent
        ? IsInvestmentGrowthPositive
        : IsInvestmentPeriodProfit;
    public bool IsInvestmentTotalProfit => InvestmentTotalProfitLossPln >= 0m;
    public bool IsCashNegative => AvailableCashPln < 0m;

    public bool HasTopSpendings => TopSpendings.Count > 0;
    public bool HasTopIncomes => TopIncomes.Count > 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public DashboardViewModel(
        ICashFlowRepository cashFlowRepository,
        IInvestmentRepository investmentRepository,
        IOverviewAnalyticsService analyticsService,
        ILocalizationService? localization = null,
        Func<DateOnly>? todayProvider = null)
    {
        _cashFlowRepository = cashFlowRepository;
        _investmentRepository = investmentRepository;
        _analyticsService = analyticsService;
        _localization = localization ?? LocalizationService.Current;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));

        _selectedChartYear = _todayProvider().Year;
        _localization.LanguageChanged += OnLanguageChanged;

        RebuildSnapshot();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_currentSnapshot is not null)
        {
            ApplySnapshot(_currentSnapshot);
        }
    }

    partial void OnSelectedPeriodChanged(OverviewPeriod value)
    {
        RebuildSnapshot();
    }

    partial void OnSelectedChartYearChanged(int value)
    {
        RebuildSnapshot();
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
            await _cashFlowRepository.InitializeAsync();
            await _investmentRepository.InitializeAsync();

            var cashFlowTask = _cashFlowRepository.GetAllAsync();
            var txTask = _investmentRepository.GetAllTransactionsAsync();
            var pricesTask = _investmentRepository.GetAllMarketPricesAsync();
            var fxTask = _investmentRepository.GetAllFxRatesAsync();

            await Task.WhenAll(cashFlowTask, txTask, pricesTask, fxTask);

            _cachedCashFlow = cashFlowTask.Result;
            _cachedTransactions = txTask.Result;
            _cachedMarketPrices = pricesTask.Result;
            _cachedFxRates = fxTask.Result;

            RebuildSnapshot();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = _localization.Format(LocalizationKeys.OverviewLoadError, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectPeriod(OverviewPeriod period) => SelectedPeriod = period;

    [RelayCommand]
    private void PreviousChartYear()
    {
        if (SelectedChartYear > 1)
        {
            SelectedChartYear--;
        }
    }

    [RelayCommand]
    private void NextChartYear()
    {
        if (SelectedChartYear < 9999)
        {
            SelectedChartYear++;
        }
    }

    private void RebuildSnapshot()
    {
        var snapshot = _analyticsService.BuildSnapshot(
            _cachedCashFlow,
            _cachedTransactions,
            _cachedMarketPrices,
            _cachedFxRates,
            SelectedPeriod,
            SelectedChartYear,
            _todayProvider());

        _currentSnapshot = snapshot;
        ApplySnapshot(snapshot);
    }

    private void ApplySnapshot(OverviewSnapshot snapshot)
    {
        PeriodRangeDisplay = FormatPeriodRange(snapshot);

        TotalIncomePln = snapshot.TotalIncomePln;
        TotalSpendingPln = snapshot.TotalSpendingPln;
        NetBalancePln = snapshot.NetBalancePln;
        SavingsRatePercent = snapshot.SavingsRatePercent;
        HasIncomeForSavingsRate = snapshot.HasIncomeForSavingsRate;

        NetBalanceSubtext = snapshot.HasIncomeForSavingsRate
            ? _localization.Format(LocalizationKeys.OverviewSavingsRate, snapshot.SavingsRatePercent)
            : snapshot.TotalSpendingPln > 0m
                ? _localization.GetString(LocalizationKeys.OverviewNoIncomeInPeriod)
                : _localization.GetString(LocalizationKeys.OverviewNoCashFlow);

        ApplyRankings(snapshot);

        IncomeSubtext = TopIncomes.Count > 0
            ? _localization.Format(LocalizationKeys.OverviewTopCategoryPrefix, TopIncomes[0].Name, TopIncomes[0].SharePercent)
            : _localization.GetString(LocalizationKeys.OverviewNoIncomesRecorded);

        SpendingSubtext = TopSpendings.Count > 0
            ? _localization.Format(LocalizationKeys.OverviewTopCategoryPrefix, TopSpendings[0].Name, TopSpendings[0].SharePercent)
            : _localization.GetString(LocalizationKeys.OverviewNoSpendingsRecorded);

        ChartYearTotalIncomePln = snapshot.ChartYearTotalIncomePln;
        ChartYearTotalSpendingPln = snapshot.ChartYearTotalSpendingPln;
        ChartYearNetBalancePln = snapshot.ChartYearNetBalancePln;
        HasMonthlyChartData = snapshot.HasMonthlyChartData;
        RebuildMonthlyChart(snapshot.YearlyMonthlyBars);

        var inv = snapshot.Investments;
        CurrentPortfolioValuePln = inv.CurrentPortfolioValuePln;
        HoldingsMarketValuePln = inv.HoldingsMarketValuePln;
        AvailableCashPln = inv.AvailableCashPln;
        InvestmentStartValuePln = inv.StartValuePln;
        InvestmentEndValuePln = inv.EndValuePln;
        InvestmentWalletGrowthPln = inv.WalletGrowthPln;
        InvestmentWalletGrowthPercent = inv.WalletGrowthPercent;
        HasInvestmentWalletGrowthPercent = inv.HasWalletGrowthPercent;
        InvestmentPeriodProfitLossPln = inv.PeriodProfitLossPln;
        InvestmentPeriodReturnPercent = inv.PeriodReturnPercent;
        InvestmentTotalProfitLossPln = inv.TotalProfitLossPln;
        InvestmentTotalProfitLossPercent = inv.TotalProfitLossPercent;
        InvestmentPeriodContributionsPln = inv.PeriodNetContributionsPln;
        InvestmentPeriodDividendsPln = inv.PeriodDividendsAndInterestPln;
        InvestmentPeriodTxCount = inv.PeriodTransactionCount;
        HasInvestments = inv.HasInvestments;

        InvestmentsKpiSubtext = !inv.HasInvestments
            ? _localization.GetString(LocalizationKeys.OverviewNoInvestmentsRecorded)
            : inv.HasWalletGrowthPercent
                ? _localization.Format(
                    LocalizationKeys.OverviewPeriodGrowthPrefix,
                    inv.WalletGrowthPln,
                    inv.WalletGrowthPercent)
                : _localization.Format(
                    LocalizationKeys.OverviewPeriodPlPrefix,
                    inv.PeriodProfitLossPln,
                    inv.PeriodReturnPercent);

        InvestmentStartSubtext = _localization.Format(LocalizationKeys.OverviewFromStartValue, inv.StartValuePln);
        InvestmentTxCountSubtext = _localization.Format(LocalizationKeys.OverviewTransactionsCount, inv.PeriodTransactionCount);

        RebuildWalletGrowthChart(inv, snapshot.Period);
    }

    private void ApplyRankings(OverviewSnapshot snapshot)
    {
        string defaultSpendingName = _localization.GetString(LocalizationKeys.SpendingsDefaultCategory);
        string defaultIncomeName = _localization.GetString(LocalizationKeys.IncomesDefaultCategory);

        TopSpendings.Clear();
        foreach (var item in snapshot.TopSpendings.Take(TopRankingLimit))
        {
            TopSpendings.Add(string.IsNullOrWhiteSpace(item.Name)
                ? item with { Name = defaultSpendingName }
                : item);
        }

        TopIncomes.Clear();
        foreach (var item in snapshot.TopIncomes.Take(TopRankingLimit))
        {
            TopIncomes.Add(string.IsNullOrWhiteSpace(item.Name)
                ? item with { Name = defaultIncomeName }
                : item);
        }

        OnPropertyChanged(nameof(HasTopSpendings));
        OnPropertyChanged(nameof(HasTopIncomes));
    }

    private void RebuildMonthlyChart(IReadOnlyList<MonthlyCashFlowBar> bars)
    {
        var incomeValues = bars.Select(b => (double)b.IncomePln).ToArray();
        var spendingValues = bars.Select(b => (double)b.SpendingPln).ToArray();
        var monthLabels = Enumerable.Range(1, 12)
            .Select(m => _localization.GetAbbreviatedMonthName(m))
            .ToArray();

        // Wider green income bars sit behind narrower red spending bars so both remain visible even when equal or reversed.
        MonthlyCashFlowSeries = new ISeries[]
        {
            new ColumnSeries<double>
            {
                Name = _localization.GetString(LocalizationKeys.OverviewLegendIncomes),
                Values = incomeValues,
                IgnoresBarPosition = true,
                MaxBarWidth = 28,
                Rx = 4,
                Ry = 4,
                ZIndex = 1,
                Fill = new SolidColorPaint(new SKColor(76, 175, 80, 185)),
                Stroke = new SolidColorPaint(SKColor.Parse("#51CD59"), 1.5f),
                YToolTipLabelFormatter = point => FormatTooltipCurrency(point.Coordinate.PrimaryValue)
            },
            new ColumnSeries<double>
            {
                Name = _localization.GetString(LocalizationKeys.OverviewLegendSpendings),
                Values = spendingValues,
                IgnoresBarPosition = true,
                MaxBarWidth = 17,
                Rx = 4,
                Ry = 4,
                ZIndex = 2,
                Fill = new SolidColorPaint(new SKColor(239, 83, 80, 225)),
                Stroke = new SolidColorPaint(SKColor.Parse("#FF7976"), 1.5f),
                YToolTipLabelFormatter = point => FormatTooltipCurrency(point.Coordinate.PrimaryValue)
            }
        };

        MonthlyXAxes = new[]
        {
            new Axis
            {
                Labels = monthLabels,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#A0A0A0")),
                TextSize = 11,
                MinStep = 1,
                ForceStepToMin = true,
                SeparatorsPaint = null
            }
        };

        MonthlyYAxes = new[]
        {
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#888888")),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2E2E2E"), 1),
                Labeler = FormatAxisCurrency
            }
        };
    }

    private void RebuildWalletGrowthChart(InvestmentGrowthSummary investments, OverviewPeriod period)
    {
        var points = investments.HistoryPoints;
        HasWalletGrowthChart = investments.HasInvestments && points.Count > 0;
        if (!HasWalletGrowthChart)
        {
            WalletGrowthSeries = Array.Empty<ISeries>();
            WalletGrowthXAxes = Array.Empty<Axis>();
            WalletGrowthYAxes = Array.Empty<Axis>();
            return;
        }

        var values = points.Select(p => (double)p.ValuePln).ToArray();
        bool spansMultipleYears = points[0].Date.Year != points[^1].Date.Year;
        var labels = points.Select(p => FormatHistoryPointLabel(p, period, spansMultipleYears)).ToArray();

        bool isPositiveTrend = investments.HasWalletGrowthPercent
            ? investments.IsWalletGrowthPositive
            : investments.IsPeriodProfit;

        SKColor strokeColor = isPositiveTrend
            ? SKColor.Parse("#4CAF50")
            : SKColor.Parse("#EF5350");

        SKColor fillColor = isPositiveTrend
            ? new SKColor(76, 175, 80, 50)
            : new SKColor(239, 83, 80, 50);

        WalletGrowthSeries = new ISeries[]
        {
            new LineSeries<double>
            {
                Name = _localization.GetString(LocalizationKeys.OverviewWalletSeriesName),
                Values = values,
                LineSmoothness = 0.2,
                Stroke = new SolidColorPaint(strokeColor, 2.5f),
                Fill = new SolidColorPaint(fillColor),
                GeometrySize = points.Count <= 16 ? 7 : 0,
                GeometryFill = new SolidColorPaint(SKColor.Parse("#1A1A1A")),
                GeometryStroke = new SolidColorPaint(strokeColor, 2f),
                YToolTipLabelFormatter = point => FormatTooltipCurrency(point.Coordinate.PrimaryValue)
            }
        };

        WalletGrowthXAxes = new[]
        {
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#A0A0A0")),
                TextSize = 11,
                MinStep = 1,
                ForceStepToMin = points.Count <= 12,
                SeparatorsPaint = null
            }
        };

        WalletGrowthYAxes = new[]
        {
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#888888")),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2E2E2E"), 1),
                Labeler = FormatAxisCurrency
            }
        };
    }

    private string FormatPeriodRange(OverviewSnapshot snapshot)
    {
        if (snapshot.Period == OverviewPeriod.AllTime || snapshot.PeriodStart is null || snapshot.PeriodEnd is null)
        {
            return _localization.GetString(LocalizationKeys.OverviewRangeAllTime);
        }

        var start = snapshot.PeriodStart.Value;
        var end = snapshot.PeriodEnd.Value;
        if (start.Year == end.Year && start.Month == end.Month)
        {
            string monthName = CapitalizeFirst(_localization.GetMonthName(end.Month));
            return $"{monthName} {end.Year}";
        }

        string startAbbr = _localization.GetAbbreviatedMonthName(start.Month);
        string endAbbr = _localization.GetAbbreviatedMonthName(end.Month);
        return $"{startAbbr} {start.Year} – {endAbbr} {end.Year}";
    }

    private string FormatHistoryPointLabel(WalletHistoryPoint point, OverviewPeriod period, bool spansMultipleYears)
    {
        if (point.IsPeriodStartMarker)
        {
            return _localization.GetString(LocalizationKeys.OverviewPointStart);
        }

        if (point.IsCurrentMarketSnapshot && period == OverviewPeriod.Month)
        {
            return _localization.GetString(LocalizationKeys.OverviewPointNow);
        }

        string monthAbbr = _localization.GetAbbreviatedMonthName(point.Date.Month);
        if (period == OverviewPeriod.Month)
        {
            return $"{point.Date.Day} {monthAbbr}";
        }

        return spansMultipleYears
            ? $"{monthAbbr} '{point.Date.Year % 100:D2}"
            : monthAbbr;
    }

    private string FormatAxisCurrency(double value)
    {
        double abs = Math.Abs(value);
        if (abs >= 1_000_000)
        {
            return $"{(value / 1_000_000d).ToString("0.#", _localization.CurrentCulture)}M zł";
        }

        if (abs >= 10_000)
        {
            return $"{(value / 1_000d).ToString("0.#", _localization.CurrentCulture)}k zł";
        }

        return $"{value.ToString("N0", _localization.CurrentCulture)} zł";
    }

    private string FormatTooltipCurrency(double value) =>
        $"{value.ToString("N2", _localization.CurrentCulture)} zł";

    private string CapitalizeFirst(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return char.ToUpper(value[0], _localization.CurrentCulture) + value[1..];
    }
}
