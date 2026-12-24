using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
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
    string TargetLabel,
    string Notes);

public sealed record SavingsAllocationItem(
    string Label,
    decimal AmountPln,
    decimal WeightPercent,
    string ColorHex);

public partial class SavingsViewModel : ObservableObject
{
    private const string UnallocatedColorHex = "#F1C40F";

    private readonly ISavingsRepository _repository;
    private readonly ISavingsCalculator _calculator;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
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
    [NotifyPropertyChangedFor(nameof(CanWithdrawFromAccount))]
    private decimal _totalBalancePln;

    [ObservableProperty]
    private decimal _allocatedToGoalsPln;

    [ObservableProperty]
    private decimal _unallocatedBalancePln;

    [ObservableProperty]
    private decimal _totalGoalsTargetPln;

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
    public bool CanWithdrawFromAccount => TotalBalancePln > 0m;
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
        Func<DateOnly>? todayProvider = null)
    {
        _repository = repository;
        _calculator = calculator;
        _dialogService = dialogService;
        _localization = localization ?? LocalizationService.Current;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _localization.LanguageChanged += OnLanguageChanged;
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
            _allGoals = _allGoals.OrderBy(g => g.TargetDate).ThenBy(g => g.Id).ToList();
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
                _allGoals = _allGoals.OrderBy(g => g.TargetDate).ThenBy(g => g.Id).ToList();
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
            item.SavedAmount);

        if (!_dialogService.Confirm(confirmTitle, confirmMessage))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _repository.DeleteGoalAsync(item.Id);
            _allGoals.RemoveAll(g => g.Id == item.Id);
            foreach (var tx in _allTransactions.Where(t => t.GoalId == item.Id))
            {
                tx.GoalId = null;
            }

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
    private Task DepositToAccountAsync() => RecordTransferAsync(SavingsTxType.Deposit, preselectedGoalId: null);

    [RelayCommand]
    private Task WithdrawFromAccountAsync()
    {
        int? preferredGoalId = null;
        if (UnallocatedBalancePln <= 0m && _currentSnapshot is not null)
        {
            var firstFunded = _currentSnapshot.GoalProgress.FirstOrDefault(p => p.SavedAmount > 0m);
            preferredGoalId = firstFunded?.Goal.Id;
        }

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
            row.Amount,
            row.TargetLabel);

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
            SetStatus(() => _localization.Format(LocalizationKeys.SavingsStatusTransactionDeleted, deletedAmount));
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
        if (IsBusy)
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
            int? goalId = saved.GoalId;
            SetStatus(() => _localization.Format(
                LocalizationKeys.SavingsStatusTransferSaved,
                _localization.FormatSavingsTransactionType(txType),
                amount,
                ResolveTargetLabel(goalId)));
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
        var options = new List<SavingsTransferTargetOption>
        {
            new(null, _localization.GetString(LocalizationKeys.SavingsGeneralAccount), Math.Max(0m, UnallocatedBalancePln))
        };

        var balanceByGoalId = (_currentSnapshot?.GoalProgress ?? Array.Empty<SavingsGoalProgress>())
            .ToDictionary(p => p.Goal.Id, p => Math.Max(0m, p.SavedAmount));

        foreach (var goal in _allGoals)
        {
            options.Add(new SavingsTransferTargetOption(
                goal.Id,
                goal.Name,
                balanceByGoalId.GetValueOrDefault(goal.Id)));
        }

        return options;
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
        TotalBalancePln = summary.TotalBalancePln;
        AllocatedToGoalsPln = summary.AllocatedToGoalsPln;
        UnallocatedBalancePln = summary.UnallocatedBalancePln;
        TotalGoalsTargetPln = summary.TotalGoalsTargetPln;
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

        MonthlyBreakdownSubtext = _localization.Format(
            LocalizationKeys.SavingsMonthlyBreakdown,
            summary.MonthlyDepositsPln,
            summary.MonthlyWithdrawalsPln);

        OnPropertyChanged(nameof(HasAnyGoals));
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
            string rangeText = string.Format(
                CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd} → {1:yyyy-MM-dd}",
                progress.Goal.StartDate,
                progress.Goal.TargetDate);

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

        IEnumerable<SavingsTransaction> query = _allTransactions;
        if (!string.Equals(SelectedHistoryFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<SavingsTxType>(SelectedHistoryFilter, ignoreCase: true, out var filterType))
        {
            query = query.Where(t => t.Type == filterType);
        }

        string search = HistorySearchQuery.Trim();
        foreach (var tx in query)
        {
            string targetLabel = ResolveTargetLabel(tx.GoalId);
            if (!string.IsNullOrEmpty(search) &&
                !targetLabel.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !tx.Notes.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool isDeposit = tx.Type == SavingsTxType.Deposit;
            string sign = isDeposit ? "+" : "-";
            string amountDisplay = $"{sign}{tx.Amount.ToString("N2", _localization.CurrentCulture)} zł";

            HistoryTransactions.Add(new SavingsHistoryRowItem(
                tx,
                tx.Id,
                tx.Date,
                tx.Type,
                tx.Amount,
                amountDisplay,
                isDeposit,
                targetLabel,
                tx.Notes));
        }

        OnPropertyChanged(nameof(HasHistoryTransactions));
    }

    private void RebuildAllocationChart(SavingsSnapshot snapshot)
    {
        AllocationLegend.Clear();

        var slices = new List<(string Label, decimal Amount, string ColorHex)>();
        foreach (var progress in snapshot.GoalProgress)
        {
            if (progress.SavedAmount > 0m)
            {
                slices.Add((progress.Goal.Name, progress.SavedAmount, progress.Goal.ColorHex));
            }
        }

        if (snapshot.Summary.UnallocatedBalancePln > 0m)
        {
            slices.Add((
                _localization.GetString(LocalizationKeys.SavingsUnallocatedSlice),
                snapshot.Summary.UnallocatedBalancePln,
                UnallocatedColorHex));
        }

        slices = slices.OrderByDescending(s => s.Amount).ToList();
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
                Fill = new SolidColorPaint(SKColor.Parse(slice.ColorHex)),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2)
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

        if (progress.DaysRemaining == 0)
        {
            return _localization.GetString(LocalizationKeys.SavingsGoalDueToday);
        }

        if (progress.DaysRemaining > 0)
        {
            return _localization.Format(LocalizationKeys.SavingsGoalDaysLeft, progress.DaysRemaining);
        }

        return _localization.Format(LocalizationKeys.SavingsGoalOverdueDays, Math.Abs(progress.DaysRemaining));
    }

    private string ResolveTargetLabel(int? goalId)
    {
        if (!goalId.HasValue)
        {
            return _localization.GetString(LocalizationKeys.SavingsGeneralAccount);
        }

        var goal = _allGoals.FirstOrDefault(g => g.Id == goalId.Value);
        return goal is not null ? goal.Name : _localization.GetString(LocalizationKeys.SavingsGeneralAccount);
    }
}

