using System.Collections.ObjectModel;
using System.Globalization;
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

public enum SavingsGoalFilterMode
{
    All,
    Active,
    Completed
}

public sealed record SavingsGoalCardItem(
    SavingsGoal Goal,
    int Id,
    string Name,
    decimal TargetAmount,
    decimal SavedAmount,
    decimal RemainingAmount,
    decimal CompletionRatio,
    double ClampedProgressPercent,
    SavingsPeriodType PeriodType,
    string PeriodRangeText,
    bool HasPeriodRange,
    string PeriodStatusText,
    string ColorHex,
    string Notes,
    bool HasNotes,
    bool IsCompleted,
    bool IsOverdue,
    bool CanWithdraw);

public sealed record SavingsHistoryRowItem(
    SavingsTransaction Transaction,
    int Id,
    DateOnly Date,
    SavingsTxType Type,
    decimal Amount,
    string SignedAmountDisplay,
    bool IsDeposit,
    string GoalName,
    string Notes);

public sealed record SavingsAllocationItem(
    string Label,
    decimal AmountPln,
    decimal WeightPercent,
    string ColorHex);

public partial class SavingsViewModel : ObservableObject
{
    private readonly ISavingsRepository _repository;
    private readonly ISavingsCalculator _calculator;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private readonly Func<DateOnly> _todayProvider;

    private List<SavingsGoal> _allGoals = new();
    private List<SavingsTransaction> _allTransactions = new();
    private SavingsSnapshot? _currentSnapshot;
    private bool _hasLoadedOnce;
    private Func<string>? _statusFormatter;

    public ObservableCollection<SavingsGoalCardItem> Goals { get; } = new();
    public ObservableCollection<SavingsHistoryRowItem> HistoryTransactions { get; } = new();
    public ObservableCollection<SavingsAllocationItem> AllocationLegend { get; } = new();

    public IReadOnlyList<string> HistoryTypeFilters { get; } =
        new[] { "All" }.Concat(Enum.GetNames<SavingsTxType>()).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanWithdrawFromGoals))]
    private decimal _totalSavedPln;

    [ObservableProperty]
    private decimal _totalGoalsTargetPln;

    [ObservableProperty]
    private decimal _totalRemainingPln;

    [ObservableProperty]
    private decimal _overallCompletionRatio;

    [ObservableProperty]
    private decimal _monthlyDepositsPln;

    [ObservableProperty]
    private decimal _monthlyWithdrawalsPln;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonthlyNetPositive))]
    private decimal _monthlyNetChangePln;

    [ObservableProperty]
    private int _activeGoalsCount;

    [ObservableProperty]
    private int _completedGoalsCount;

    [ObservableProperty]
    private string _goalsSummarySubtext = string.Empty;

    [ObservableProperty]
    private string _overallProgressSubtext = string.Empty;

    [ObservableProperty]
    private string _monthlyBreakdownSubtext = string.Empty;

    [ObservableProperty]
    private ISeries[] _allocationSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryTabSelected))]
    private bool _isGoalsTabSelected = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllGoalsFilterSelected))]
    [NotifyPropertyChangedFor(nameof(IsActiveGoalsFilterSelected))]
    [NotifyPropertyChangedFor(nameof(IsCompletedGoalsFilterSelected))]
    private SavingsGoalFilterMode _goalFilter = SavingsGoalFilterMode.All;

    [ObservableProperty]
    private string _selectedHistoryFilter = "All";

    [ObservableProperty]
    private string _historySearchQuery = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public bool IsMonthlyNetPositive => MonthlyNetChangePln >= 0m;
    public bool CanDepositToGoals => _allGoals.Count > 0;
    public bool CanWithdrawFromGoals => TotalSavedPln > 0m && _allGoals.Count > 0;
    public bool IsHistoryTabSelected => !IsGoalsTabSelected;
    public bool IsAllGoalsFilterSelected => GoalFilter == SavingsGoalFilterMode.All;
    public bool IsActiveGoalsFilterSelected => GoalFilter == SavingsGoalFilterMode.Active;
    public bool IsCompletedGoalsFilterSelected => GoalFilter == SavingsGoalFilterMode.Completed;
    public bool HasGoals => Goals.Count > 0;
    public bool HasAnyGoals => _allGoals.Count > 0;
    public bool HasHistoryTransactions => HistoryTransactions.Count > 0;
    public bool HasAllocation => AllocationLegend.Count > 0;

    public string EmptyGoalsMessage => _localization.GetString(
        HasAnyGoals
            ? LocalizationKeys.SavingsEmptyFilteredGoals
            : LocalizationKeys.SavingsEmptyGoals);

    public SavingsViewModel(
        ISavingsRepository repository,
        ISavingsCalculator calculator,
        IDialogService dialogService,
        ILocalizationService? localization = null,
        Func<DateOnly>? todayProvider = null,
        ICurrencyService? currency = null)
    {
        _repository = repository;
        _calculator = calculator;
        _dialogService = dialogService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }

        OnPropertyChanged(nameof(EmptyGoalsMessage));
        RebuildPresentation();
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }

        RebuildPresentation();
    }

    private void SetStatus(Func<string> formatter)
    {
        _statusFormatter = formatter;
        StatusMessage = formatter();
    }

    partial void OnGoalFilterChanged(SavingsGoalFilterMode value)
    {
        RebuildGoalsCollection();
    }

    partial void OnSelectedHistoryFilterChanged(string value)
    {
        RebuildHistoryCollection();
    }

    partial void OnHistorySearchQueryChanged(string value)
    {
        RebuildHistoryCollection();
    }

    public void ClearInMemoryData()
    {
        _allGoals.Clear();
        _allTransactions.Clear();
        _hasLoadedOnce = true;
        _statusFormatter = null;
        GoalFilter = SavingsGoalFilterMode.All;
        SelectedHistoryFilter = "All";
        HistorySearchQuery = string.Empty;
        StatusMessage = string.Empty;
        Recalculate();
    }

    [RelayCommand]
    public async Task EnsureLoadedAsync()
    {
        if (_hasLoadedOnce || IsBusy)
        {
            return;
        }

        await LoadAsync();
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
            _allGoals = (await _repository.GetAllGoalsAsync()).ToList();
            _allTransactions = (await _repository.GetAllTransactionsAsync()).ToList();

            _hasLoadedOnce = true;
            Recalculate();

            int goalsCount = _allGoals.Count;
            int txCount = _allTransactions.Count;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusLoaded, goalsCount, txCount));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusLoadFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddGoalAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var created = await _dialogService.ShowSavingsGoalDialogAsync();
        if (created is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await _repository.AddGoalAsync(created);
            _allGoals.Add(saved);
            SortGoalsInMemory();
            Recalculate();

            string goalName = saved.Name;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalAdded, goalName));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalSaveFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EditGoalAsync(SavingsGoalCardItem? item)
    {
        if (IsBusy || item is null)
        {
            return;
        }

        var updated = await _dialogService.ShowSavingsGoalDialogAsync(item.Goal);
        if (updated is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.UpdateGoalAsync(updated);
            int idx = _allGoals.FindIndex(g => g.Id == updated.Id);
            if (idx >= 0)
            {
                _allGoals[idx] = updated;
                SortGoalsInMemory();
            }

            Recalculate();

            string goalName = updated.Name;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalUpdated, goalName));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalSaveFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteGoalAsync(SavingsGoalCardItem? item)
    {
        if (IsBusy || item is null)
        {
            return;
        }

        string confirmTitle = _localization.GetString(LocalizationKeys.SavingsDeleteGoalConfirmTitle);
        string confirmMessage = _localization.Format(
            LocalizationKeys.SavingsDeleteGoalConfirmMessage,
            item.Name,
            _currency.FormatAmount(item.SavedAmount, _localization.CurrentCulture));

        if (!_dialogService.Confirm(confirmTitle, confirmMessage))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.DeleteGoalAsync(item.Id);
            _allGoals.RemoveAll(g => g.Id == item.Id);
            _allTransactions.RemoveAll(t => t.GoalId == item.Id);

            Recalculate();

            string goalName = item.Name;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalDeleted, goalName));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusGoalDeleteFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task DepositMoneyAsync() => RecordTransferAsync(SavingsTxType.Deposit, preselectedGoalId: null);

    [RelayCommand]
    private Task WithdrawMoneyAsync()
    {
        int? preferredGoalId = _currentSnapshot?.GoalProgress
            .FirstOrDefault(p => p.SavedAmount > 0m)
            ?.Goal.Id;

        return RecordTransferAsync(SavingsTxType.Withdrawal, preferredGoalId);
    }

    [RelayCommand]
    private Task DepositToGoalAsync(SavingsGoalCardItem? item) =>
        item is null ? Task.CompletedTask : RecordTransferAsync(SavingsTxType.Deposit, item.Id);

    [RelayCommand]
    private Task WithdrawFromGoalAsync(SavingsGoalCardItem? item) =>
        item is null ? Task.CompletedTask : RecordTransferAsync(SavingsTxType.Withdrawal, item.Id);

    [RelayCommand]
    private async Task DeleteTransactionAsync(SavingsHistoryRowItem? row)
    {
        if (IsBusy || row is null)
        {
            return;
        }

        string confirmTitle = _localization.GetString(LocalizationKeys.SavingsDeleteTxConfirmTitle);
        string confirmMessage = _localization.Format(
            LocalizationKeys.SavingsDeleteTxConfirmMessage,
            _localization.FormatSavingsTransactionType(row.Type),
            _currency.FormatAmount(row.Amount, _localization.CurrentCulture),
            row.GoalName);

        if (!_dialogService.Confirm(confirmTitle, confirmMessage))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.DeleteTransactionAsync(row.Id);
            _allTransactions.RemoveAll(t => t.Id == row.Id);
            Recalculate();

            decimal deletedAmount = row.Amount;
            SetStatus(() => _localization.Format(
                LocalizationKeys.SavingsStatusTransactionDeleted,
                _currency.FormatAmount(deletedAmount, _localization.CurrentCulture)));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusTransactionDeleteFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectGoalsTab() => IsGoalsTabSelected = true;

    [RelayCommand]
    private void SelectHistoryTab() => IsGoalsTabSelected = false;

    [RelayCommand]
    private void SetGoalFilter(SavingsGoalFilterMode mode) => GoalFilter = mode;

    private async Task RecordTransferAsync(SavingsTxType initialType, int? preselectedGoalId)
    {
        if (IsBusy || _allGoals.Count == 0)
        {
            return;
        }

        var options = BuildTargetOptions();
        var created = await _dialogService.ShowSavingsTransferDialogAsync(initialType, options, preselectedGoalId);
        if (created is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await _repository.AddTransactionAsync(created);
            _allTransactions.Insert(0, saved);
            _allTransactions = _allTransactions
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.Id)
                .ToList();

            Recalculate();

            var txType = saved.Type;
            decimal amount = saved.Amount;
            int goalId = saved.GoalId;
            SetStatus(() => _localization.Format(
                LocalizationKeys.SavingsStatusTransferSaved,
                _localization.FormatSavingsTransactionType(txType),
                _currency.FormatAmount(amount, _localization.CurrentCulture),
                ResolveGoalName(goalId)));
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusTransferSaveFailed, message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private IReadOnlyList<SavingsTransferTargetOption> BuildTargetOptions()
    {
        var balanceByGoalId = (_currentSnapshot?.GoalProgress ?? Array.Empty<SavingsGoalProgress>())
            .ToDictionary(p => p.Goal.Id, p => Math.Max(0m, p.SavedAmount));

        return _allGoals
            .Select(goal => new SavingsTransferTargetOption(
                goal.Id,
                goal.Name,
                balanceByGoalId.GetValueOrDefault(goal.Id)))
            .ToList();
    }

    private void SortGoalsInMemory()
    {
        _allGoals = _allGoals
            .OrderBy(g => g.TargetDate.HasValue ? 0 : 1)
            .ThenBy(g => g.TargetDate ?? DateOnly.MaxValue)
            .ThenBy(g => g.Id)
            .ToList();
    }

    public void Recalculate()
    {
        _currentSnapshot = _calculator.Calculate(_allGoals, _allTransactions, _todayProvider());
        RebuildPresentation();
    }

    private void RebuildPresentation()
    {
        var snapshot = _currentSnapshot;
        if (snapshot is null)
        {
            return;
        }

        SavingsSummary summary = snapshot.Summary;
        TotalSavedPln = summary.TotalSavedPln;
        TotalGoalsTargetPln = summary.TotalGoalsTargetPln;
        TotalRemainingPln = summary.TotalRemainingPln;
        OverallCompletionRatio = summary.OverallCompletionRatio;
        MonthlyDepositsPln = summary.MonthlyDepositsPln;
        MonthlyWithdrawalsPln = summary.MonthlyWithdrawalsPln;
        MonthlyNetChangePln = summary.MonthlyNetChangePln;
        ActiveGoalsCount = summary.ActiveGoalsCount;
        CompletedGoalsCount = summary.CompletedGoalsCount;

        GoalsSummarySubtext = _localization.Format(
            LocalizationKeys.SavingsGoalsSummary,
            summary.ActiveGoalsCount,
            summary.CompletedGoalsCount);

        OverallProgressSubtext = _localization.Format(
            LocalizationKeys.SavingsOverallProgressSubtext,
            summary.TotalSavedPln,
            summary.TotalGoalsTargetPln,
            _currency.Symbol);

        MonthlyBreakdownSubtext = _localization.Format(
            LocalizationKeys.SavingsMonthlyBreakdown,
            summary.MonthlyDepositsPln,
            summary.MonthlyWithdrawalsPln,
            _currency.Symbol);

        OnPropertyChanged(nameof(HasAnyGoals));
        OnPropertyChanged(nameof(CanDepositToGoals));
        OnPropertyChanged(nameof(CanWithdrawFromGoals));
        OnPropertyChanged(nameof(EmptyGoalsMessage));

        RebuildGoalsCollection();
        RebuildHistoryCollection();
        RebuildAllocationChart(snapshot);
    }

    private void RebuildGoalsCollection()
    {
        Goals.Clear();
        if (_currentSnapshot is null)
        {
            OnPropertyChanged(nameof(HasGoals));
            OnPropertyChanged(nameof(EmptyGoalsMessage));
            return;
        }

        IEnumerable<SavingsGoalProgress> query = _currentSnapshot.GoalProgress;
        query = GoalFilter switch
        {
            SavingsGoalFilterMode.Active => query.Where(p => !p.IsCompleted),
            SavingsGoalFilterMode.Completed => query.Where(p => p.IsCompleted),
            _ => query
        };

        foreach (var progress in query)
        {
            bool hasPeriodRange = !progress.IsIndefinite &&
                                  progress.Goal.StartDate.HasValue &&
                                  progress.Goal.TargetDate.HasValue;

            string rangeText = hasPeriodRange
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd} → {1:yyyy-MM-dd}",
                    progress.Goal.StartDate!.Value,
                    progress.Goal.TargetDate!.Value)
                : string.Empty;

            string statusText = FormatPeriodStatus(progress);

            Goals.Add(new SavingsGoalCardItem(
                progress.Goal,
                progress.Goal.Id,
                progress.Goal.Name,
                progress.Goal.TargetAmount,
                progress.SavedAmount,
                progress.RemainingAmount,
                progress.CompletionRatio,
                (double)progress.ClampedProgressPercent,
                progress.Goal.PeriodType,
                rangeText,
                hasPeriodRange,
                statusText,
                progress.Goal.ColorHex,
                progress.Goal.Notes,
                !string.IsNullOrWhiteSpace(progress.Goal.Notes),
                progress.IsCompleted,
                progress.IsOverdue,
                progress.SavedAmount > 0m));
        }

        OnPropertyChanged(nameof(HasGoals));
        OnPropertyChanged(nameof(EmptyGoalsMessage));
    }

    private void RebuildHistoryCollection()
    {
        HistoryTransactions.Clear();

        var goalNamesById = new Dictionary<int, string>(_allGoals.Count);
        foreach (var goal in _allGoals)
        {
            goalNamesById[goal.Id] = goal.Name;
        }

        IEnumerable<SavingsTransaction> query = _allTransactions;
        if (!string.Equals(SelectedHistoryFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<SavingsTxType>(SelectedHistoryFilter, ignoreCase: true, out var filterType))
        {
            query = query.Where(t => t.Type == filterType);
        }

        string search = HistorySearchQuery.Trim();
        foreach (var tx in query)
        {
            string goalName = goalNamesById.GetValueOrDefault(tx.GoalId, string.Empty);
            if (!string.IsNullOrEmpty(search) &&
                !goalName.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !tx.Notes.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool isDeposit = tx.Type == SavingsTxType.Deposit;
            string sign = isDeposit ? "+" : "-";
            string amountDisplay = $"{sign}{_currency.FormatAmount(tx.Amount, _localization.CurrentCulture)}";

            HistoryTransactions.Add(new SavingsHistoryRowItem(
                tx,
                tx.Id,
                tx.Date,
                tx.Type,
                tx.Amount,
                amountDisplay,
                isDeposit,
                goalName,
                tx.Notes));
        }

        OnPropertyChanged(nameof(HasHistoryTransactions));
    }

    private void RebuildAllocationChart(SavingsSnapshot snapshot)
    {
        AllocationLegend.Clear();

        var slices = snapshot.GoalProgress
            .Where(p => p.SavedAmount > 0m)
            .Select(p => (Label: p.Goal.Name, Amount: p.SavedAmount, p.Goal.ColorHex))
            .OrderByDescending(s => s.Amount)
            .ToList();

        decimal total = slices.Sum(s => s.Amount);

        if (total <= 0m)
        {
            AllocationSeries = Array.Empty<ISeries>();
            OnPropertyChanged(nameof(HasAllocation));
            return;
        }

        var series = new List<ISeries>(slices.Count);
        foreach (var slice in slices)
        {
            AllocationLegend.Add(new SavingsAllocationItem(
                slice.Label,
                slice.Amount,
                slice.Amount / total,
                slice.ColorHex));

            series.Add(new PieSeries<double>
            {
                Name = slice.Label,
                Values = new[] { (double)slice.Amount },
                InnerRadius = 56,
                HoverPushout = 5,
                Fill = new SolidColorPaint(ChartColorHelper.ParseOrDefault(slice.ColorHex, "#2ECC71")),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2),
                ToolTipLabelFormatter = point => _currency.FormatAmount(ChartColorHelper.SafeToDecimal(point.Coordinate.PrimaryValue), _localization.CurrentCulture)
            });
        }

        AllocationSeries = series.ToArray();
        OnPropertyChanged(nameof(HasAllocation));
    }

    private string FormatPeriodStatus(SavingsGoalProgress progress)
    {
        if (progress.IsCompleted)
        {
            return _localization.GetString(LocalizationKeys.SavingsGoalCompletedBadge);
        }

        if (progress.IsIndefinite || !progress.DaysRemaining.HasValue)
        {
            return _localization.GetString(LocalizationKeys.SavingsGoalNoDeadline);
        }

        if (progress.DaysRemaining.Value == 0)
        {
            return _localization.GetString(LocalizationKeys.SavingsGoalDueToday);
        }

        if (progress.DaysRemaining.Value > 0)
        {
            return _localization.Format(LocalizationKeys.SavingsGoalDaysLeft, progress.DaysRemaining.Value);
        }

        return _localization.Format(LocalizationKeys.SavingsGoalOverdueDays, Math.Abs(progress.DaysRemaining.Value));
    }

    private string ResolveGoalName(int goalId) =>
        _allGoals.FirstOrDefault(g => g.Id == goalId)?.Name ?? string.Empty;
}
