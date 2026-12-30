using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace FinanceTracker.ViewModel;

public sealed record OverviewMonthOption(int Month, string DisplayName);

public partial class DashboardViewModel : ObservableObject
{
    private const int TopRankingLimit = 5;
    private const int TopSavingsGoalsLimit = 5;
    private const int DefaultYearLookback = 5;

    private readonly ICashFlowRepository _cashFlowRepository;
    private readonly IInvestmentRepository _investmentRepository;
    private readonly ISavingsRepository? _savingsRepository;
    private readonly IOverviewAnalyticsService _analyticsService;
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private readonly Func<DateOnly> _todayProvider;
    private readonly IMarketDataService? _marketDataService;
    private readonly IPolishBondCalculator? _bondCalculator;

    private IReadOnlyList<CashFlowItem> _cachedCashFlow = Array.Empty<CashFlowItem>();
    private IReadOnlyList<InvestmentTransaction> _cachedTransactions = Array.Empty<InvestmentTransaction>();
    private IReadOnlyDictionary<string, MarketPriceEntry> _cachedMarketPrices =
        new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, decimal> _cachedFxRates =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<MarketPriceHistoryEntry> _cachedPriceHistory = Array.Empty<MarketPriceHistoryEntry>();
    private IReadOnlyDictionary<string, PolishBondTermsEntry> _cachedBondTerms =
        new Dictionary<string, PolishBondTermsEntry>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<SavingsGoal> _cachedSavingsGoals = Array.Empty<SavingsGoal>();
    private IReadOnlyList<SavingsTransaction> _cachedSavingsTransactions = Array.Empty<SavingsTransaction>();

    private OverviewSnapshot? _currentSnapshot;
    private bool _suppressRebuild;

    public ObservableCollection<CategoryRankingItem> TopSpendings { get; } = new();
    public ObservableCollection<CategoryRankingItem> TopIncomes { get; } = new();
    public ObservableCollection<SavingsGoalOverviewItem> SavingsGoals { get; } = new();
    public ObservableCollection<OverviewMonthOption> MonthOptions { get; } = new();
    public ObservableCollection<int> AvailablePeriodYears { get; } = new();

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
    private int _selectedPeriodMonth;

    [ObservableProperty]
    private int _selectedPeriodYear;

    [ObservableProperty]
    private OverviewMonthOption? _selectedMonthOption;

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
    private decimal _savingsTotalSavedPln;

    [ObservableProperty]
    private decimal _savingsTotalTargetPln;

    [ObservableProperty]
    private decimal _savingsTotalRemainingPln;

    [ObservableProperty]
    private decimal _savingsOverallCompletionRatio;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSavingsPeriodNetPositive))]
    private decimal _savingsPeriodNetChangePln;

    [ObservableProperty]
    private bool _hasSavingsGoals;

    [ObservableProperty]
    private string _savingsGoalsSummarySubtext = string.Empty;

    [ObservableProperty]
    private string _savingsOverallProgressSubtext = string.Empty;

    [ObservableProperty]
    private string _savingsPeriodBreakdownSubtext = string.Empty;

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
    public bool IsSavingsPeriodNetPositive => SavingsPeriodNetChangePln >= 0m;

    public bool HasTopSpendings => TopSpendings.Count > 0;
    public bool HasTopIncomes => TopIncomes.Count > 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public DashboardViewModel(
        ICashFlowRepository cashFlowRepository,
        IInvestmentRepository investmentRepository,
        IOverviewAnalyticsService analyticsService,
        ISavingsRepository? savingsRepository = null,
        ILocalizationService? localization = null,
        Func<DateOnly>? todayProvider = null,
        ICurrencyService? currency = null,
        IMarketDataService? marketDataService = null,
        IPolishBondCalculator? bondCalculator = null)
    {
        _cashFlowRepository = cashFlowRepository;
        _investmentRepository = investmentRepository;
        _savingsRepository = savingsRepository;
        _analyticsService = analyticsService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _marketDataService = marketDataService;
        _bondCalculator = bondCalculator;

        var today = _todayProvider();
        _selectedPeriodMonth = today.Month;
        _selectedPeriodYear = today.Year;
        _selectedChartYear = today.Year;
        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;

        RebuildMonthOptions();
        RebuildAvailablePeriodYears();
        RebuildSnapshot();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RebuildMonthOptions();
        if (_currentSnapshot is not null)
        {
            ApplySnapshot(_currentSnapshot);
        }
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        if (_currentSnapshot is not null)
        {
            ApplySnapshot(_currentSnapshot);
        }
    }

    partial void OnSelectedPeriodChanged(OverviewPeriod value)
    {
        if (!_suppressRebuild)
        {
            RebuildSnapshot();
        }
    }

    partial void OnSelectedChartYearChanged(int value)
    {
        if (!_suppressRebuild)
        {
            RebuildSnapshot();
        }
    }

    partial void OnSelectedMonthOptionChanged(OverviewMonthOption? value)
    {
        if (_suppressRebuild || value is null)
        {
            return;
        }

        if (SelectedPeriodMonth != value.Month)
        {
            SelectedPeriodMonth = value.Month;
        }
    }

    partial void OnSelectedPeriodMonthChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 12);
        if (clamped != value)
        {
            SelectedPeriodMonth = clamped;
            return;
        }

        SyncSelectedMonthOption(clamped);

        if (!_suppressRebuild)
        {
            RebuildSnapshot();
        }
    }

    partial void OnSelectedPeriodYearChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 9999);
        if (clamped != value)
        {
            SelectedPeriodYear = clamped;
            return;
        }

        EnsureYearAvailable(clamped);

        if (_suppressRebuild)
        {
            return;
        }

        _suppressRebuild = true;
        try
        {
            SelectedChartYear = clamped;
        }
        finally
        {
            _suppressRebuild = false;
        }

        RebuildSnapshot();
    }

    public void ClearInMemoryData()
    {
        _cachedCashFlow = Array.Empty<CashFlowItem>();
        _cachedTransactions = Array.Empty<InvestmentTransaction>();
        _cachedMarketPrices = new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
        _cachedFxRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        _cachedPriceHistory = Array.Empty<MarketPriceHistoryEntry>();
        _cachedBondTerms = new Dictionary<string, PolishBondTermsEntry>(StringComparer.OrdinalIgnoreCase);
        _cachedSavingsGoals = Array.Empty<SavingsGoal>();
        _cachedSavingsTransactions = Array.Empty<SavingsTransaction>();
        StatusMessage = string.Empty;

        RebuildAvailablePeriodYears();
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
            if (_savingsRepository is not null)
            {
                await _savingsRepository.InitializeAsync();
            }

            var cashFlowTask = _cashFlowRepository.GetAllAsync();
            var txTask = _investmentRepository.GetAllTransactionsAsync();
            var pricesTask = _investmentRepository.GetAllMarketPricesAsync();
            var fxTask = _investmentRepository.GetAllFxRatesAsync();
            var historyTask = _investmentRepository.GetAllMarketPriceHistoryAsync();
            var bondTermsTask = _investmentRepository.GetAllPolishBondTermsAsync();
            var savingsGoalsTask = _savingsRepository is not null
                ? _savingsRepository.GetAllGoalsAsync()
                : Task.FromResult<IReadOnlyList<SavingsGoal>>(Array.Empty<SavingsGoal>());
            var savingsTxTask = _savingsRepository is not null
                ? _savingsRepository.GetAllTransactionsAsync()
                : Task.FromResult<IReadOnlyList<SavingsTransaction>>(Array.Empty<SavingsTransaction>());

            await Task.WhenAll(
                cashFlowTask,
                txTask,
                pricesTask,
                fxTask,
                historyTask,
                bondTermsTask,
                savingsGoalsTask,
                savingsTxTask);

            _cachedCashFlow = cashFlowTask.Result;
            _cachedTransactions = txTask.Result;
            _cachedMarketPrices = pricesTask.Result;
            _cachedFxRates = fxTask.Result;
            _cachedPriceHistory = historyTask.Result;
            _cachedBondTerms = bondTermsTask.Result;
            _cachedSavingsGoals = savingsGoalsTask.Result;
            _cachedSavingsTransactions = savingsTxTask.Result;

            if (_marketDataService is not null && _cachedTransactions.Count > 0)
            {
                var newlySynced = await MarketPriceHistorySynchronizer.SyncMissingHistoryAsync(
                    _investmentRepository,
                    _marketDataService,
                    _bondCalculator,
                    _cachedTransactions,
                    _todayProvider());
                if (newlySynced.Count > 0)
                {
                    _cachedPriceHistory = await _investmentRepository.GetAllMarketPriceHistoryAsync();
                }
            }

            RebuildAvailablePeriodYears();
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
    private void PreviousPeriodMonth() => ShiftPeriodMonth(-1);

    [RelayCommand]
    private void NextPeriodMonth() => ShiftPeriodMonth(1);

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

    private void ShiftPeriodMonth(int deltaMonths)
    {
        var current = new DateOnly(SelectedPeriodYear, SelectedPeriodMonth, 1);
        if ((deltaMonths < 0 && current.Year == 1 && current.Month == 1) ||
            (deltaMonths > 0 && current.Year == 9999 && current.Month == 12))
        {
            return;
        }

        var next = current.AddMonths(deltaMonths);
        bool yearChanged = next.Year != SelectedPeriodYear;

        _suppressRebuild = true;
        try
        {
            SelectedPeriodYear = next.Year;
            SelectedPeriodMonth = next.Month;
            if (yearChanged)
            {
                SelectedChartYear = next.Year;
            }
        }
        finally
        {
            _suppressRebuild = false;
        }

        RebuildSnapshot();
    }

    private void RebuildMonthOptions()
    {
        _suppressRebuild = true;
        try
        {
            MonthOptions.Clear();
            for (int m = 1; m <= 12; m++)
            {
                MonthOptions.Add(new OverviewMonthOption(m, CapitalizeFirst(_localization.GetMonthName(m))));
            }

            SyncSelectedMonthOption(SelectedPeriodMonth);
        }
        finally
        {
            _suppressRebuild = false;
        }
    }

    private void SyncSelectedMonthOption(int month)
    {
        var match = MonthOptions.FirstOrDefault(o => o.Month == month);
        if (!Equals(SelectedMonthOption, match))
        {
            bool previous = _suppressRebuild;
            _suppressRebuild = true;
            try
            {
                SelectedMonthOption = match;
            }
            finally
            {
                _suppressRebuild = previous;
            }
        }
    }

    private void RebuildAvailablePeriodYears()
    {
        var today = _todayProvider();
        int minYear = today.Year - DefaultYearLookback;
        int maxYear = today.Year + 1;

        foreach (var item in _cachedCashFlow)
        {
            if (item.Year is >= 1 and <= 9999)
            {
                minYear = Math.Min(minYear, item.Year);
                maxYear = Math.Max(maxYear, item.Year);
            }
        }

        foreach (var tx in _cachedTransactions)
        {
            minYear = Math.Min(minYear, tx.Date.Year);
            maxYear = Math.Max(maxYear, tx.Date.Year);
        }

        foreach (var tx in _cachedSavingsTransactions)
        {
            minYear = Math.Min(minYear, tx.Date.Year);
            maxYear = Math.Max(maxYear, tx.Date.Year);
        }

        minYear = Math.Max(1, Math.Min(minYear, SelectedPeriodYear));
        maxYear = Math.Min(9999, Math.Max(maxYear, SelectedPeriodYear));

        var desired = new List<int>(maxYear - minYear + 1);
        for (int y = maxYear; y >= minYear; y--)
        {
            desired.Add(y);
        }

        if (AvailablePeriodYears.SequenceEqual(desired))
        {
            return;
        }

        bool previous = _suppressRebuild;
        _suppressRebuild = true;
        try
        {
            int currentYear = SelectedPeriodYear;
            AvailablePeriodYears.Clear();
            foreach (int y in desired)
            {
                AvailablePeriodYears.Add(y);
            }

            // Re-affirm selection so ComboBox keeps the bound year after ItemsSource resets.
            OnPropertyChanged(nameof(SelectedPeriodYear));
            SelectedPeriodYear = currentYear;
        }
        finally
        {
            _suppressRebuild = previous;
        }
    }

    private void EnsureYearAvailable(int year)
    {
        if (AvailablePeriodYears.Contains(year))
        {
            return;
        }

        int insertIndex = 0;
        while (insertIndex < AvailablePeriodYears.Count && AvailablePeriodYears[insertIndex] > year)
        {
            insertIndex++;
        }

        AvailablePeriodYears.Insert(insertIndex, year);
    }

    private void RebuildSnapshot()
    {
        var selectedMonth = new DateOnly(SelectedPeriodYear, SelectedPeriodMonth, 1);
        var snapshot = _analyticsService.BuildSnapshot(
            _cachedCashFlow,
            _cachedTransactions,
            _cachedMarketPrices,
            _cachedFxRates,
            SelectedPeriod,
            SelectedChartYear,
            _todayProvider(),
            _cachedSavingsGoals,
            _cachedSavingsTransactions,
            selectedMonth,
            _cachedPriceHistory,
            _cachedBondTerms);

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
                    _currency.FormatSignedAmount(inv.WalletGrowthPln, _localization.CurrentCulture),
                    inv.WalletGrowthPercent)
                : _localization.Format(
                    LocalizationKeys.OverviewPeriodPlPrefix,
                    _currency.FormatSignedAmount(inv.PeriodProfitLossPln, _localization.CurrentCulture),
                    inv.PeriodReturnPercent);

        InvestmentStartSubtext = _localization.Format(
            LocalizationKeys.OverviewFromStartValue,
            _currency.FormatAmount(inv.StartValuePln, _localization.CurrentCulture));
        InvestmentTxCountSubtext = _localization.Format(LocalizationKeys.OverviewTransactionsCount, inv.PeriodTransactionCount);

        RebuildWalletGrowthChart(inv, snapshot.Period);
        ApplySavingsSummary(snapshot.Savings);
    }

    private void ApplySavingsSummary(SavingsOverviewSummary savings)
    {
        SavingsTotalSavedPln = savings.TotalSavedPln;
        SavingsTotalTargetPln = savings.TotalGoalsTargetPln;
        SavingsTotalRemainingPln = savings.TotalRemainingPln;
        SavingsOverallCompletionRatio = savings.OverallCompletionRatio;
        SavingsPeriodNetChangePln = savings.PeriodNetChangePln;
        HasSavingsGoals = savings.HasGoals;

        SavingsGoalsSummarySubtext = _localization.Format(
            LocalizationKeys.SavingsGoalsSummary,
            savings.ActiveGoalsCount,
            savings.CompletedGoalsCount);

        SavingsOverallProgressSubtext = _localization.Format(
            LocalizationKeys.SavingsOverallProgressSubtext,
            savings.TotalSavedPln,
            savings.TotalGoalsTargetPln,
            _currency.Symbol);

        SavingsPeriodBreakdownSubtext = _localization.Format(
            LocalizationKeys.SavingsMonthlyBreakdown,
            savings.PeriodDepositsPln,
            savings.PeriodWithdrawalsPln,
            _currency.Symbol);

        SavingsGoals.Clear();
        foreach (var goal in savings.Goals.Take(TopSavingsGoalsLimit))
        {
            SavingsGoals.Add(goal);
        }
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

        MonthlyCashFlowSeries = new ISeries[]
        {
            new ColumnSeries<double>
            {
                Name = _localization.GetString(LocalizationKeys.OverviewLegendIncomes),
                Values = incomeValues,
                MaxBarWidth = 14,
                Padding = 2.5,
                Rx = 3.5,
                Ry = 3.5,
                Fill = new LinearGradientPaint(
                    new[] { SKColor.Parse("#52C767"), SKColor.Parse("#2B7A39") },
                    new SKPoint(0.5f, 0f),
                    new SKPoint(0.5f, 1f)),
                Stroke = null,
                YToolTipLabelFormatter = point => FormatTooltipCurrency(point.Coordinate.PrimaryValue)
            },
            new ColumnSeries<double>
            {
                Name = _localization.GetString(LocalizationKeys.OverviewLegendSpendings),
                Values = spendingValues,
                MaxBarWidth = 14,
                Padding = 2.5,
                Rx = 3.5,
                Ry = 3.5,
                Fill = new LinearGradientPaint(
                    new[] { SKColor.Parse("#EF6461"), SKColor.Parse("#B0302E") },
                    new SKPoint(0.5f, 0f),
                    new SKPoint(0.5f, 1f)),
                Stroke = null,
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
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2A2A2A"), 1),
                ZeroPaint = new SolidColorPaint(SKColor.Parse("#3A3A3A"), 1),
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

    private string FormatAxisCurrency(double value) =>
        _currency.FormatCompactAmount(value, _localization.CurrentCulture);

    private string FormatTooltipCurrency(double value) =>
        _currency.FormatAmount(ChartColorHelper.SafeToDecimal(value), _localization.CurrentCulture);

    private string CapitalizeFirst(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return char.ToUpper(value[0], _localization.CurrentCulture) + value[1..];
    }
}
