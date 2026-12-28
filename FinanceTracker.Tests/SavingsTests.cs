using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null) =>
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

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5) => NextConfirmResult;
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
    public void SavingsCalculator_ComputesGoalBalancesIndefiniteAndStatuses()
    {
        var today = new DateOnly(2026, 6, 15);
        var goals = new[]
        {
            new SavingsGoal
            {
                Id = 1,
                Name = "Emergency Fund",
                TargetAmount = 10000m,
                PeriodType = SavingsPeriodType.Indefinite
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
            new SavingsTransaction { Id = 3, Date = new DateOnly(2026, 6, 5), Type = SavingsTxType.Deposit, Amount = 1500m, GoalId = 3 },
            new SavingsTransaction { Id = 4, Date = new DateOnly(2026, 6, 10), Type = SavingsTxType.Withdrawal, Amount = 500m, GoalId = 3 }
        };

        var snapshot = new SavingsCalculator().Calculate(goals, transactions, today);

        Assert.Equal(7500m, snapshot.Summary.TotalSavedPln);
        Assert.Equal(15000m, snapshot.Summary.TotalGoalsTargetPln);
        Assert.Equal(8000m, snapshot.Summary.TotalRemainingPln);
        // Overall completion caps overfunded goals at target: (4000 + 2000 + 1000) / 15000.
        Assert.Equal(7000m / 15000m, snapshot.Summary.OverallCompletionRatio, precision: 6);
        Assert.Equal(4000m, snapshot.Summary.MonthlyDepositsPln);
        Assert.Equal(500m, snapshot.Summary.MonthlyWithdrawalsPln);
        Assert.Equal(3500m, snapshot.Summary.MonthlyNetChangePln);
        Assert.Equal(2, snapshot.Summary.ActiveGoalsCount);
        Assert.Equal(1, snapshot.Summary.CompletedGoalsCount);

        var emergency = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 1);
        Assert.Equal(0.4m, emergency.CompletionRatio);
        Assert.Equal(40m, emergency.ClampedProgressPercent);
        Assert.Equal(6000m, emergency.RemainingAmount);
        Assert.True(emergency.IsIndefinite);
        Assert.Null(emergency.DaysRemaining);
        Assert.Null(emergency.TotalPeriodDays);
        Assert.False(emergency.IsCompleted);
        Assert.False(emergency.IsOverdue);

        var vacation = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 2);
        Assert.Equal(1.25m, vacation.CompletionRatio);
        Assert.Equal(100m, vacation.ClampedProgressPercent);
        Assert.Equal(0m, vacation.RemainingAmount);
        Assert.True(vacation.IsCompleted);
        Assert.False(vacation.IsOverdue);

        var laptop = Assert.Single(snapshot.GoalProgress, g => g.Goal.Id == 3);
        Assert.Equal(1000m, laptop.SavedAmount);
        Assert.True(laptop.IsOverdue);
        Assert.Equal(-14, laptop.DaysRemaining);
    }

    [Fact]
    public async Task SqliteSavingsRepository_CrudIndefiniteGoalAndCascadeDelete()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var indefiniteGoal = await repo.AddGoalAsync(new SavingsGoal
        {
            Name = "  Rainy Day  ",
            TargetAmount = 15000m,
            PeriodType = SavingsPeriodType.Indefinite,
            ColorHex = "#2ECC71"
        });

        Assert.True(indefiniteGoal.Id > 0);
        Assert.Equal("Rainy Day", indefiniteGoal.Name);
        Assert.Null(indefiniteGoal.StartDate);
        Assert.Null(indefiniteGoal.TargetDate);

        var datedGoal = await repo.AddGoalAsync(new SavingsGoal
        {
            Name = "Car Fund",
            TargetAmount = 25000m,
            PeriodType = SavingsPeriodType.Yearly,
            StartDate = new DateOnly(2026, 1, 1),
            TargetDate = new DateOnly(2027, 1, 1),
            ColorHex = "#3498DB",
            Notes = "Used car"
        });

        datedGoal.TargetAmount = 30000m;
        await repo.UpdateGoalAsync(datedGoal);

        var goals = await repo.GetAllGoalsAsync();
        Assert.Equal(2, goals.Count);
        Assert.Equal("Car Fund", goals[0].Name);
        Assert.Equal(30000m, goals[0].TargetAmount);
        Assert.Equal("Rainy Day", goals[1].Name);
        Assert.Null(goals[1].TargetDate);

        var deposit = await repo.AddTransactionAsync(new SavingsTransaction
        {
            Date = new DateOnly(2026, 6, 1),
            Type = SavingsTxType.Deposit,
            Amount = 5000m,
            GoalId = datedGoal.Id,
            Notes = "Initial transfer"
        });
        Assert.True(deposit.Id > 0);

        await repo.DeleteGoalAsync(datedGoal.Id);

        Assert.Single(await repo.GetAllGoalsAsync());
        Assert.Empty(await repo.GetAllTransactionsAsync());
    }

    [Fact]
    public async Task Migration_UpgradesFromInitialSavingsSchemaRemovesGeneralRowsAndAllowsIndefiniteGoals()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        await using (var db = new InvestmentsDbContext(options))
        {
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261224000000_AddSavingsTables");

            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO savings_goals (id, name, target_amount, period_type, start_date, target_date, color_hex, notes, created_at_utc) VALUES (1, 'Vacation', '2000', 0, '2026-01-01', '2026-02-01', '#2ECC71', '', '2026-01-01T00:00:00Z');");
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO savings_transactions (id, tx_date, tx_type, amount, goal_id, notes, created_at_utc) VALUES (1, '2026-01-10', 0, '500', 1, 'For trip', '2026-01-10T00:00:00Z');");
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO savings_transactions (id, tx_date, tx_type, amount, goal_id, notes, created_at_utc) VALUES (2, '2026-01-11', 0, '300', NULL, 'Legacy general', '2026-01-11T00:00:00Z');");
        }

        var repo = new SqliteSavingsRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();

        var transactions = await repo.GetAllTransactionsAsync();
        var preserved = Assert.Single(transactions);
        Assert.Equal(1, preserved.GoalId);
        Assert.Equal(500m, preserved.Amount);

        var indefinite = await repo.AddGoalAsync(new SavingsGoal
        {
            Name = "Open Goal",
            TargetAmount = 5000m,
            PeriodType = SavingsPeriodType.Indefinite
        });
        Assert.Null(indefinite.StartDate);
        Assert.Null(indefinite.TargetDate);
    }

    [Fact]
    public void SavingsGoalEditorViewModel_PeriodPresetsIndefiniteAndValidation()
    {
        var today = new DateOnly(2026, 3, 10);
        var vm = new SavingsGoalEditorViewModel(todayProvider: () => today);

        Assert.Equal(SavingsPeriodType.Monthly, vm.PeriodType);
        Assert.True(vm.ShowsDates);
        Assert.Equal(new DateTime(2026, 4, 10), vm.TargetDate);

        vm.PeriodType = SavingsPeriodType.Quarterly;
        Assert.Equal(new DateTime(2026, 6, 10), vm.TargetDate);

        vm.PeriodType = SavingsPeriodType.Yearly;
        Assert.Equal(new DateTime(2027, 3, 10), vm.TargetDate);

        vm.PeriodType = SavingsPeriodType.Indefinite;
        Assert.False(vm.ShowsDates);

        vm.Name = "Freedom Fund";
        vm.TargetAmountText = "50 000";
        bool? closedWith = null;
        vm.RequestClose += ok => closedWith = ok;
        vm.SaveCommand.Execute(null);

        Assert.True(closedWith);
        Assert.NotNull(vm.Result);
        Assert.Equal(SavingsPeriodType.Indefinite, vm.Result.PeriodType);
        Assert.Null(vm.Result.StartDate);
        Assert.Null(vm.Result.TargetDate);

        var vm2 = new SavingsGoalEditorViewModel(vm.Result, todayProvider: () => today);
        Assert.False(vm2.ShowsDates);
        vm2.PeriodType = SavingsPeriodType.Monthly;
        Assert.True(vm2.ShowsDates);
        Assert.Equal(new DateTime(2026, 3, 10), vm2.StartDate);
        Assert.Equal(new DateTime(2026, 4, 10), vm2.TargetDate);

        vm2.TargetDate = new DateTime(2026, 3, 1);
        vm2.SaveCommand.Execute(null);
        Assert.Null(vm2.Result);
        Assert.True(vm2.HasError);
    }

    [Fact]
    public void SavingsTransferViewModel_PreventsOverdrawOnGoal()
    {
        var localization = new LocalizationService();
        var options = new[]
        {
            new SavingsTransferTargetOption(1, "Vacation", 300m),
            new SavingsTransferTargetOption(2, "Emergency", 1000m)
        };

        var vm = new SavingsTransferViewModel(SavingsTxType.Withdrawal, options, preselectedGoalId: 1, localization: localization);
        Assert.Equal(1, vm.SelectedTarget.GoalId);

        vm.AmountText = "400";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
        Assert.Contains("Vacation", vm.ErrorMessage);

        vm.AmountText = "250";
        vm.Notes = "  Flight booking  ";
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.Result);
        Assert.Equal(SavingsTxType.Withdrawal, vm.Result.Type);
        Assert.Equal(250m, vm.Result.Amount);
        Assert.Equal(1, vm.Result.GoalId);
        Assert.Equal("Flight booking", vm.Result.Notes);
    }

    [Fact]
    public async Task SavingsViewModel_FullWorkflowFiltersIndefiniteAndLanguageSwitch()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var dialog = new StubSavingsDialogService();
        var localization = new LocalizationService();
        var today = new DateOnly(2026, 6, 15);
        var vm = new SavingsViewModel(repo, new SavingsCalculator(), dialog, localization, () => today);

        await vm.EnsureLoadedAsync();
        Assert.Empty(vm.Goals);
        Assert.False(vm.CanDepositToGoals);
        Assert.False(vm.CanWithdrawFromGoals);

        dialog.NextGoal = new SavingsGoal
        {
            Name = "Holiday",
            TargetAmount = 2000m,
            PeriodType = SavingsPeriodType.Indefinite,
            ColorHex = "#3498DB"
        };
        await vm.AddGoalCommand.ExecuteAsync(null);
        Assert.Single(vm.Goals);
        Assert.True(vm.CanDepositToGoals);
        Assert.False(vm.Goals[0].HasPeriodRange);
        Assert.Equal("No deadline", vm.Goals[0].PeriodStatusText);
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
        Assert.Equal(1000m, vm.TotalSavedPln);
        Assert.Equal(1000m, vm.TotalRemainingPln);
        Assert.Equal(0.5m, vm.Goals[0].CompletionRatio);
        Assert.True(vm.Goals[0].CanWithdraw);
        Assert.True(vm.CanWithdrawFromGoals);
        Assert.True(vm.HasAllocation);
        Assert.Single(vm.AllocationLegend);

        dialog.NextTransfer = new SavingsTransaction
        {
            Date = today,
            Type = SavingsTxType.Withdrawal,
            Amount = 200m,
            GoalId = goalId,
            Notes = "Partial withdrawal"
        };
        await vm.WithdrawFromGoalCommand.ExecuteAsync(vm.Goals[0]);
        Assert.Equal(800m, vm.TotalSavedPln);
        Assert.Equal(800m, vm.Goals[0].SavedAmount);
        Assert.Equal(0.4m, vm.Goals[0].CompletionRatio);

        vm.SetGoalFilterCommand.Execute(SavingsGoalFilterMode.Completed);
        Assert.Empty(vm.Goals);
        vm.SetGoalFilterCommand.Execute(SavingsGoalFilterMode.Active);
        Assert.Single(vm.Goals);

        vm.SelectedHistoryFilter = "Withdrawal";
        Assert.Single(vm.HistoryTransactions);
        vm.SelectedHistoryFilter = "All";
        vm.HistorySearchQuery = "June";
        Assert.Single(vm.HistoryTransactions);
        vm.HistorySearchQuery = string.Empty;
        Assert.Equal(2, vm.HistoryTransactions.Count);

        localization.SetLanguage(AppLanguage.Polish);
        Assert.Equal("Bez terminu", vm.Goals[0].PeriodStatusText);
        Assert.Contains("Aktywne: 1", vm.GoalsSummarySubtext);

        await vm.DeleteGoalCommand.ExecuteAsync(vm.Goals[0]);
        Assert.Empty(vm.Goals);
        Assert.Empty(vm.HistoryTransactions);
        Assert.Equal(0m, vm.TotalSavedPln);
        Assert.False(vm.CanDepositToGoals);
    }

    [Fact]
    public void SavingsGoalEditorViewModel_MaxYearDateAndDispose_DoNotThrowOrLeakSubscriptions()
    {
        Assert.Equal(
            DateOnly.MaxValue,
            SavingsGoalEditorViewModel.CalculatePeriodEnd(new DateOnly(9999, 12, 15), SavingsPeriodType.Yearly));
        Assert.Equal(
            DateOnly.MaxValue,
            SavingsGoalEditorViewModel.CalculatePeriodEnd(new DateOnly(9999, 12, 15), SavingsPeriodType.Monthly));

        var localization = new LocalizationService();
        var goalVm = new SavingsGoalEditorViewModel(localization: localization);
        var transferVm = new SavingsTransferViewModel(
            SavingsTxType.Deposit,
            new[] { new SavingsTransferTargetOption(1, "Fund", 100m) },
            localization: localization);

        int goalPropertyChanges = 0;
        int transferPropertyChanges = 0;
        goalVm.PropertyChanged += (_, _) => goalPropertyChanges++;
        transferVm.PropertyChanged += (_, _) => transferPropertyChanges++;

        goalVm.Dispose();
        transferVm.Dispose();

        localization.SetLanguage(AppLanguage.Polish);
        Assert.Equal(0, goalPropertyChanges);
        Assert.Equal(0, transferPropertyChanges);
    }
}
