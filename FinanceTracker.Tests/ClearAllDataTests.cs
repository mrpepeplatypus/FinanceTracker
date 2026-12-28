using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.View.Dialogs;
using FinanceTracker.View.Settings;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

[Collection("WpfUi")]
public sealed class ClearAllDataTests
{
    private sealed class CapturingDelayDialogService : IDialogService
    {
        public bool ConfirmWithDelayResult { get; set; }
        public int ConfirmWithDelayCalls { get; private set; }
        public string? LastTitle { get; private set; }
        public string? LastMessage { get; private set; }
        public int LastDelaySeconds { get; private set; }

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
            Task.FromResult<SavingsGoal?>(null);

        public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
            SavingsTxType initialType,
            IReadOnlyList<SavingsTransferTargetOption> targetOptions,
            int? preselectedGoalId = null) =>
            Task.FromResult<SavingsTransaction?>(null);

        public bool Confirm(string title, string message) => true;

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5)
        {
            ConfirmWithDelayCalls++;
            LastTitle = title;
            LastMessage = message;
            LastDelaySeconds = delaySeconds;
            return ConfirmWithDelayResult;
        }
    }

    [Fact]
    public void DelayedConfirmDialogViewModel_RequiresFiveSecondsBeforeConfirm()
    {
        var vm = new DelayedConfirmDialogViewModel("Clear All Data", "Are you sure?", delaySeconds: 5, yesLabel: "Yes", noLabel: "No");

        bool? closedWith = null;
        vm.RequestClose += result => closedWith = result;

        Assert.Equal(5, vm.RemainingSeconds);
        Assert.False(vm.CanConfirm);
        Assert.False(vm.ConfirmCommand.CanExecute(null));
        Assert.Equal("Yes (5s)", vm.ConfirmButtonLabel);
        Assert.Equal("No", vm.NoLabel);

        vm.ConfirmCommand.Execute(null);
        Assert.Null(closedWith);

        for (int i = 0; i < 4; i++)
        {
            vm.Tick();
        }

        Assert.Equal(1, vm.RemainingSeconds);
        Assert.False(vm.CanConfirm);
        Assert.False(vm.ConfirmCommand.CanExecute(null));
        Assert.Equal("Yes (1s)", vm.ConfirmButtonLabel);

        vm.Tick();

        Assert.Equal(0, vm.RemainingSeconds);
        Assert.True(vm.CanConfirm);
        Assert.True(vm.ConfirmCommand.CanExecute(null));
        Assert.Equal("Yes", vm.ConfirmButtonLabel);

        vm.ConfirmCommand.Execute(null);
        Assert.True(closedWith);
    }

    [Fact]
    public void DelayedConfirmDialogViewModel_CancelWorksImmediatelyDuringCountdown()
    {
        var vm = new DelayedConfirmDialogViewModel("Wyczyść wszystkie dane", "Czy na pewno?", delaySeconds: 5, yesLabel: "Tak", noLabel: "Nie");

        bool? closedWith = null;
        vm.RequestClose += result => closedWith = result;

        Assert.Equal("Tak (5s)", vm.ConfirmButtonLabel);
        Assert.True(vm.CancelCommand.CanExecute(null));

        vm.CancelCommand.Execute(null);
        Assert.False(closedWith);
    }

    [Fact]
    public async Task SettingsViewModel_ClearAllData_Cancelled_LeavesDataUntouched()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        await cashFlowRepo.InitializeAsync();
        await cashFlowRepo.SaveMonthAsync(CashFlowKind.Income, 2026, 12, new[]
        {
            new CashFlowItem { Year = 2026, Month = 12, Kind = CashFlowKind.Income, Name = "Salary", Value = 5000m }
        });

        var resetService = new SqliteAppDataResetService(() => new InvestmentsDbContext(options));
        var dialog = new CapturingDelayDialogService { ConfirmWithDelayResult = false };
        var localization = new LocalizationService();
        var settingsVm = new SettingsViewModel(localization, new CurrencyService(), resetService, dialog);

        await settingsVm.ClearAllDataCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.ConfirmWithDelayCalls);
        Assert.Equal(5, dialog.LastDelaySeconds);
        Assert.Equal("Clear All Data", dialog.LastTitle);
        Assert.Contains("Are you sure", dialog.LastMessage);
        Assert.False(settingsVm.HasStatusMessage);

        var remaining = await cashFlowRepo.GetAllAsync();
        Assert.Single(remaining);
    }

    [Fact]
    public async Task SettingsViewModel_ClearAllData_Confirmed_ClearsDatabaseLegacyFileAndViewModels()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        string tempDir = Path.Combine(Path.GetTempPath(), $"FinanceTrackerResetTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string legacyJsonPath = Path.Combine(tempDir, "data.json");
        await File.WriteAllTextAsync(legacyJsonPath, "{}");

        try
        {
            Func<InvestmentsDbContext> factory = () => new InvestmentsDbContext(options);
            var cashFlowRepo = new SqliteCashFlowRepository(factory);
            var investmentRepo = new SqliteInvestmentRepository(factory);
            var savingsRepo = new SqliteSavingsRepository(factory);
            var resetService = new SqliteAppDataResetService(factory, legacyJsonPath);

            await cashFlowRepo.InitializeAsync();
            await cashFlowRepo.SaveMonthAsync(CashFlowKind.Income, 2026, 12, new[]
            {
                new CashFlowItem { Year = 2026, Month = 12, Kind = CashFlowKind.Income, Name = "Salary", Value = 8000m }
            });
            await cashFlowRepo.SaveMonthAsync(CashFlowKind.Spending, 2026, 12, new[]
            {
                new CashFlowItem { Year = 2026, Month = 12, Kind = CashFlowKind.Spending, Name = "Rent", Value = 2500m }
            });

            var goal = await savingsRepo.AddGoalAsync(new SavingsGoal
            {
                Name = "Emergency Fund",
                TargetAmount = 10000m,
                PeriodType = SavingsPeriodType.Indefinite
            });
            await savingsRepo.AddTransactionAsync(new SavingsTransaction
            {
                Date = new DateOnly(2026, 12, 10),
                Type = SavingsTxType.Deposit,
                Amount = 1500m,
                GoalId = goal.Id
            });

            await investmentRepo.AddTransactionAsync(new InvestmentTransaction
            {
                Date = new DateOnly(2026, 12, 5),
                Type = InvestmentTxType.Buy,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 10m,
                UnitPrice = 12m,
                Currency = "EUR",
                ExchangeRateToPln = 4.25m
            });
            await investmentRepo.UpsertMarketPriceAsync(new MarketPriceEntry
            {
                Ticker = "SPYL.DE",
                Price = 13m,
                Currency = "EUR",
                IsManualOverride = true
            });
            await investmentRepo.UpsertFxRateAsync(new FxRateEntry
            {
                Currency = "EUR",
                RateToPln = 4.30m,
                UpdatedAtUtc = DateTime.UtcNow
            });

            var dialog = new CapturingDelayDialogService { ConfirmWithDelayResult = true };
            var localization = new LocalizationService();
            var currency = new CurrencyService();
            var portfolioCalculator = new PortfolioCalculator();
            var analytics = new OverviewAnalyticsService(portfolioCalculator);

            var dashboardVm = new DashboardViewModel(cashFlowRepo, investmentRepo, analytics, savingsRepo, localization, () => new DateOnly(2026, 12, 25), currency);
            var incomesVm = new IncomeListVM(cashFlowRepo, dialog, localization, currency);
            var spendingsVm = new SpendingsListVM(cashFlowRepo, dialog, localization, currency);
            var savingsVm = new SavingsViewModel(savingsRepo, new SavingsCalculator(), dialog, localization, () => new DateOnly(2026, 12, 25), currency);
            var investmentsVm = new InvestmentsViewModel(investmentRepo, portfolioCalculator, dialog, localization: localization, currency: currency);
            var settingsVm = new SettingsViewModel(localization, currency, resetService, dialog);
            var mainVm = new MainWindowVM(dashboardVm, incomesVm, spendingsVm, savingsVm, investmentsVm, settingsVm, resetService);

            await dashboardVm.LoadAsync();
            await incomesVm.EnsureLoadedAsync();
            await spendingsVm.EnsureLoadedAsync();
            await savingsVm.EnsureLoadedAsync();
            await investmentsVm.LoadAsync();

            Assert.True(dashboardVm.TotalIncomePln > 0m);
            Assert.NotEmpty(incomesVm.Items);
            Assert.NotEmpty(spendingsVm.Items);
            Assert.NotEmpty(savingsVm.Goals);
            Assert.NotEmpty(investmentsVm.Holdings);

            await settingsVm.ClearAllDataCommand.ExecuteAsync(null);

            Assert.NotNull(mainVm);
            Assert.Empty(await cashFlowRepo.GetAllAsync());
            Assert.Empty(await savingsRepo.GetAllGoalsAsync());
            Assert.Empty(await savingsRepo.GetAllTransactionsAsync());
            Assert.Empty(await investmentRepo.GetAllTransactionsAsync());
            Assert.Empty(await investmentRepo.GetAllMarketPricesAsync());

            var fxRates = await investmentRepo.GetAllFxRatesAsync();
            Assert.Single(fxRates);
            Assert.Equal(1m, fxRates["PLN"]);
            Assert.False(File.Exists(legacyJsonPath));

            Assert.Empty(incomesVm.Items);
            Assert.Equal(0m, incomesVm.TotalAmount);
            Assert.Empty(spendingsVm.Items);
            Assert.Equal(0m, spendingsVm.TotalAmount);
            Assert.Empty(savingsVm.Goals);
            Assert.Empty(savingsVm.HistoryTransactions);
            Assert.Equal(0m, savingsVm.TotalSavedPln);
            Assert.Empty(investmentsVm.Holdings);
            Assert.Empty(investmentsVm.LedgerTransactions);
            Assert.Equal(0m, investmentsVm.TotalPortfolioValuePln);
            Assert.Equal(0m, dashboardVm.TotalIncomePln);
            Assert.Equal(0m, dashboardVm.TotalSpendingPln);
            Assert.False(dashboardVm.HasInvestments);
            Assert.False(dashboardVm.HasSavingsGoals);

            Assert.False(settingsVm.IsStatusError);
            Assert.Equal("All data has been cleared.", settingsVm.StatusMessage);

            localization.SetLanguage(AppLanguage.Polish);
            Assert.Equal("Wszystkie dane zostały wyczyszczone.", settingsVm.StatusMessage);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void DelayedConfirmDialogWindow_AndSettingsView_BindCountdownAndLocalization()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            try
            {
                var originalLoc = LocalizationService.Current;
                var localization = new LocalizationService();
                LocalizationService.SetCurrent(localization);

                try
                {
                    if (Application.Current is null)
                    {
                        var app = new Application();
                        app.Resources["JetBrainsMono"] = new System.Windows.Media.FontFamily(
                            new Uri("pack://application:,,,/FinanceTracker;component/Fonts/"),
                            "./#JetBrains Mono");
                        app.Resources["JetBrainsMonoSemiBold"] = new System.Windows.Media.FontFamily(
                            new Uri("pack://application:,,,/FinanceTracker;component/Fonts/SemiBold/"),
                            "./#JetBrains Mono");
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/FinanceTracker;component/View/Styles/Theme.xaml")
                        });
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/FinanceTracker;component/View/Styles/ScrollBarStyles.xaml")
                        });
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary
                        {
                            Source = new Uri("pack://application:,,,/FinanceTracker;component/View/Styles/DarkInputStyles.xaml")
                        });
                    }

                    var vm = new DelayedConfirmDialogViewModel("Clear All Data", "Are you sure?", 5, "Yes", "No");
                    var dialog = new DelayedConfirmDialogWindow(vm);

                    var yesButton = Assert.IsType<Button>(dialog.FindName("YesButton"));
                    var noButton = Assert.IsType<Button>(dialog.FindName("NoButton"));

                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

                    Assert.False(yesButton.IsEnabled);
                    Assert.Equal("Yes (5s)", yesButton.Content);
                    Assert.True(noButton.IsEnabled);
                    Assert.Equal("No", noButton.Content);

                    for (int i = 0; i < 5; i++)
                    {
                        vm.Tick();
                    }

                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

                    Assert.True(yesButton.IsEnabled);
                    Assert.Equal("Yes", yesButton.Content);

                    var settingsView = new SettingsViewUC
                    {
                        DataContext = new SettingsViewModel(localization, new CurrencyService())
                    };
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

                    var clearButton = Assert.IsType<Button>(settingsView.FindName("ClearAllDataButton"));
                    Assert.Equal("Clear All Data", clearButton.Content);

                    localization.SetLanguage(AppLanguage.Polish);
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

                    Assert.Equal("Wyczyść wszystkie dane", clearButton.Content);
                }
                finally
                {
                    LocalizationService.SetCurrent(originalLoc);
                }
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadException);
    }
}
