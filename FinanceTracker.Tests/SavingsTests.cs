using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class SavingsTests
{
    private sealed class StubSavingsDialogService : IDialogService
    {
        public SavingsGoal? NextGoal { get; set; }
        public SavingsTransaction? NextTransfer { get; set; }
        public bool NextConfirmResult { get; set; } = true;
        public SavingsTxType? LastTransferType { get; private set; }
        public int? LastTransferGoalId { get; private set; }
        public IReadOnlyList<SavingsTransferTargetOption>? LastTargetOptions { get; private set; }

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null) =>
            Task.FromResult<InvestmentTransaction?>(null);

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride) =>
            Task.FromResult<PriceOverrideDialogResult?>(null);

        public Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null) =>
            Task.FromResult(NextGoal);

        public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
            SavingsTxType initialType,
            IReadOnlyList<SavingsTransferTargetOption> targetOptions,
            int? preselectedGoalId = null)
        {
            LastTransferType = initialType;
            LastTargetOptions = targetOptions;
            LastTransferGoalId = preselectedGoalId;
            return Task.FromResult(NextTransfer);
        }

        public bool Confirm(string title, string message) => NextConfirmResult;
    }

    private static async Task<(SqliteConnection Connection, SqliteSavingsRepository Repository)> CreateInMemoryRepoAsync()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;
        var repo = new SqliteSavingsRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();
        return (conn, repo);
    }

    [Fact]
    public void SavingsCalculator_ComputesBalancesCompletionRatiosAndStatuses()
    {
        var today = new DateOnly(2026, 6, 15);
        var goals = new[]
        {
            new SavingsGoal
            {
                Id = 1,
                Name = "Emergency Fund",
                TargetAmount = 10000m,
                PeriodType = SavingsPeriodType.Yearly,
                StartDate = new DateOnly(2026, 1, 1),
                TargetDate = new DateOnly(2026, 12, 31)
            },
            new SavingsGoal
            {
                Id = 2,
                Name = "Vacation",
                TargetAmount = 2000m,
                PeriodType = SavingsPeriodType.Quarterly,
                StartDate = new DateOnly(2026, 3, 1),
                TargetDate = new DateOnly(2026, 6, 1)
            },
            new SavingsGoal
            {
                Id = 3,
                Name = "Laptop",
                TargetAmount = 3000m,
                PeriodType = SavingsPeriodType.Monthly,
                StartDate = new DateOnly(2026, 5, 1),
                TargetDate = new DateOnly(2026, 6, 1)
            }
        };

        var transactions = new[]
        {
            new SavingsTransaction { Id = 1, Date = new DateOnly(2026, 5, 10), Type = SavingsTxType.Deposit, Amount = 4000m, GoalId = 1 },
            new SavingsTransaction { Id = 2, Date = new DateOnly(2026, 6, 2), Type = SavingsTxType.Deposit, Amount = 2500m, GoalId = 2 },
            new SavingsTransaction { Id = 3, Date = new DateOnly(2026, 6, 5), Type = SavingsTxType.Deposit, Amount = 1000m, GoalId = 3 },
            new SavingsTransaction { Id = 4, Date = new DateOnly(2026, 6, 7), Type = SavingsTxType.Deposit, Amount = 1500m, GoalId = null },
            new SavingsTransaction { Id = 5, Date = new DateOnly(2026, 6, 10), Type = SavingsTxType.Withdrawal, Amount = 500m, GoalId = null }
        };

        var snapshot = new SavingsCalculator().Calculate(goals, transactions, today);

        Assert.Equal(8500m, snapshot.Summary.TotalBalancePln);
        Assert.Equal(7500m, snapshot.Summary.AllocatedToGoalsPln);
        Assert.Equal(1000m, snapshot.Summary.UnallocatedBalancePln);
        Assert.Equal(15000m, snapshot.Summary.TotalGoalsTargetPln);
        // Overall completion caps overfunded goals at target: (4000 + 2000 + 1000) / 15000.
        Assert.Equal(7000m / 15000m, snapshot.Summary.OverallCompletionRatio, precision: 6);
        Assert.Equal(5000m, snapshot.Summary.MonthlyDepositsPln);
        Assert.Equal(500m, snapshot.Summary.MonthlyWithdrawalsPln);
        Assert.Equal(4500m, snapshot.Summary.MonthlyNetChangePln);
        Assert.Equal(2, snapshot.Summary.ActiveGoalsCount);
        Assert.Equal(1, snapshot.Summary.CompletedGoalsCount);

        var emergency = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 1);
        Assert.Equal(0.4m, emergency.CompletionRatio);
        Assert.Equal(40m, emergency.ClampedProgressPercent);
        Assert.Equal(6000m, emergency.RemainingAmount);
        Assert.False(emergency.IsCompleted);
        Assert.False(emergency.IsOverdue);

        var vacation = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 2);
        Assert.Equal(1.25m, vacation.CompletionRatio);
        Assert.Equal(100m, vacation.ClampedProgressPercent);
        Assert.Equal(0m, vacation.RemainingAmount);
        Assert.True(vacation.IsCompleted);
        Assert.False(vacation.IsOverdue);

        var laptop = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 3);
        Assert.True(laptop.IsOverdue);
        Assert.Equal(-14, laptop.DaysRemaining);
    }

    [Fact]
    public async Task SqliteSavingsRepository_CrudAndDeletingGoalPreservesAccountBalance()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var goal = await repo.AddGoalAsync(new SavingsGoal
        {
            Name = "  Car Fund  ",
            TargetAmount = 25000m,
            PeriodType = SavingsPeriodType.Yearly,
            StartDate = new DateOnly(2026, 1, 1),
            TargetDate = new DateOnly(2027, 1, 1),
            ColorHex = "#3498DB",
            Notes = "  Used car  "
        });

        Assert.True(goal.Id > 0);
        Assert.Equal("Car Fund", goal.Name);

        goal.TargetAmount = 30000m;
        await repo.UpdateGoalAsync(goal);

        var goals = await repo.GetAllGoalsAsync();
        Assert.Single(goals);
        Assert.Equal(30000m, goals[0].TargetAmount);

        var deposit = await repo.AddTransactionAsync(new SavingsTransaction
        {
            Date = new DateOnly(2026, 6, 1),
            Type = SavingsTxType.Deposit,
            Amount = 5000m,
            GoalId = goal.Id,
            Notes = "Initial transfer"
        });
        Assert.True(deposit.Id > 0);

        await repo.DeleteGoalAsync(goal.Id);

        Assert.Empty(await repo.GetAllGoalsAsync());
        var remainingTxs = await repo.GetAllTransactionsAsync();
        var preserved = Assert.Single(remainingTxs);
        Assert.Null(preserved.GoalId);
        Assert.Equal(5000m, preserved.Amount);

        await repo.DeleteTransactionAsync(preserved.Id);
        Assert.Empty(await repo.GetAllTransactionsAsync());
    }

    [Fact]
    public void SavingsGoalEditorViewModel_PeriodPresetsAndValidation()
    {
        var today = new DateOnly(2026, 3, 10);
        var vm = new SavingsGoalEditorViewModel(todayProvider: () => today);

        Assert.Equal(SavingsPeriodType.Monthly, vm.PeriodType);
        Assert.Equal(new DateTime(2026, 4, 10), vm.TargetDate);

        vm.PeriodType = SavingsPeriodType.Quarterly;
        Assert.Equal(new DateTime(2026, 6, 10), vm.TargetDate);

        vm.PeriodType = SavingsPeriodType.Yearly;
        Assert.Equal(new DateTime(2027, 3, 10), vm.TargetDate);

        vm.TargetDate = new DateTime(2026, 9, 15);
        Assert.Equal(SavingsPeriodType.Custom, vm.PeriodType);

        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.Name = "Emergency";
        vm.TargetAmountText = "0";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.TargetAmountText = "12 500,50";
        vm.TargetDate = new DateTime(2026, 3, 1);
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.TargetDate = new DateTime(2026, 12, 31);
        bool? closedWith = null;
        vm.RequestClose += ok => closedWith = ok;
        vm.SaveCommand.Execute(null);

        Assert.True(closedWith);
        Assert.NotNull(vm.Result);
        Assert.Equal("Emergency", vm.Result.Name);
        Assert.Equal(12500.50m, vm.Result.TargetAmount);
        Assert.Equal(new DateOnly(2026, 12, 31), vm.Result.TargetDate);
    }

    [Fact]
    public void SavingsTransferViewModel_PreventsOverdrawOnGoalAndGeneralAccount()
    {
        var localization = new LocalizationService();
        var options = new[]
        {
            new SavingsTransferTargetOption(null, "General Savings Account", 500m),
            new SavingsTransferTargetOption(1, "Vacation", 300m)
        };

        var vm = new SavingsTransferViewModel(SavingsTxType.Withdrawal, options, preselectedGoalId: 1, localization: localization);
        Assert.Equal(1, vm.SelectedTarget.GoalId);

        vm.AmountText = "400";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
        Assert.Contains("Vacation", vm.ErrorMessage);

        vm.SelectedTarget = options[0];
        vm.AmountText = "600";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
        Assert.Contains("General Savings Account", vm.ErrorMessage);

        vm.AmountText = "250";
        vm.Notes = "  Unexpected expense  ";
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.Result);
        Assert.Equal(SavingsTxType.Withdrawal, vm.Result.Type);
        Assert.Equal(250m, vm.Result.Amount);
        Assert.Null(vm.Result.GoalId);
        Assert.Equal("Unexpected expense", vm.Result.Notes);
    }

    [Fact]
    public async Task SavingsViewModel_FullWorkflowFiltersAndLanguageSwitch()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var dialog = new StubSavingsDialogService();
        var localization = new LocalizationService();
        var today = new DateOnly(2026, 6, 15);
        var vm = new SavingsViewModel(repo, new SavingsCalculator(), dialog, localization, () => today);

        await vm.EnsureLoadedAsync();
        Assert.Empty(vm.Goals);
        Assert.Equal(0m, vm.TotalBalancePln);

        dialog.NextGoal = new SavingsGoal
        {
            Name = "Holiday",
            TargetAmount = 2000m,
            PeriodType = SavingsPeriodType.Quarterly,
            StartDate = new DateOnly(2026, 5, 1),
            TargetDate = new DateOnly(2026, 8, 1),
            ColorHex = "#3498DB"
        };
        await vm.AddGoalCommand.ExecuteAsync(null);
        Assert.Single(vm.Goals);
        int goalId = vm.Goals[0].Id;

        dialog.NextTransfer = new SavingsTransaction
        {
            Date = today,
            Type = SavingsTxType.Deposit,
            Amount = 1000m,
            GoalId = goalId,
            Notes = "June deposit"
        };
        await vm.DepositToGoalCommand.ExecuteAsync(vm.Goals[0]);

        Assert.Equal(SavingsTxType.Deposit, dialog.LastTransferType);
        Assert.Equal(goalId, dialog.LastTransferGoalId);
        Assert.Equal(1000m, vm.TotalBalancePln);
        Assert.Equal(0.5m, vm.Goals[0].CompletionRatio);
        Assert.True(vm.Goals[0].CanWithdraw);
        Assert.True(vm.HasAllocation);

        dialog.NextTransfer = new SavingsTransaction
        {
            Date = today,
            Type = SavingsTxType.Deposit,
            Amount = 500m,
            GoalId = null,
            Notes = "General buffer"
        };
        await vm.DepositToAccountCommand.ExecuteAsync(null);
        Assert.Equal(1500m, vm.TotalBalancePln);
        Assert.Equal(500m, vm.UnallocatedBalancePln);
        Assert.Equal(2, vm.AllocationLegend.Count);

        dialog.NextTransfer = new SavingsTransaction
        {
            Date = today,
            Type = SavingsTxType.Withdrawal,
            Amount = 200m,
            GoalId = goalId,
            Notes = "Partial withdrawal"
        };
        await vm.WithdrawFromGoalCommand.ExecuteAsync(vm.Goals[0]);
        Assert.Equal(1300m, vm.TotalBalancePln);
        Assert.Equal(800m, vm.Goals[0].SavedAmount);
        Assert.Equal(0.4m, vm.Goals[0].CompletionRatio);

        vm.SetGoalFilterCommand.Execute(SavingsGoalFilterMode.Completed);
        Assert.Empty(vm.Goals);
        vm.SetGoalFilterCommand.Execute(SavingsGoalFilterMode.Active);
        Assert.Single(vm.Goals);

        vm.SelectedHistoryFilter = "Withdrawal";
        Assert.Single(vm.HistoryTransactions);
        vm.SelectedHistoryFilter = "All";
        vm.HistorySearchQuery = "buffer";
        Assert.Single(vm.HistoryTransactions);
        vm.HistorySearchQuery = string.Empty;
        Assert.Equal(3, vm.HistoryTransactions.Count);

        localization.SetLanguage(AppLanguage.Polish);
        Assert.Contains(vm.AllocationLegend, x => x.Label == "Konto ogólne (nieprzypisane)");
        Assert.Contains("Aktywne: 1", vm.GoalsSummarySubtext);

        await vm.DeleteGoalCommand.ExecuteAsync(vm.Goals[0]);
        Assert.Empty(vm.Goals);
        Assert.Equal(1300m, vm.TotalBalancePln);
        Assert.Equal(1300m, vm.UnallocatedBalancePln);
    }
}

