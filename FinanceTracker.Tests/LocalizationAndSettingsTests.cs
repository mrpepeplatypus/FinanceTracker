using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FinanceTracker.Converters;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.View.CashFlow;
using FinanceTracker.View.Dashboard;
using FinanceTracker.View.InvestmentsView;
using FinanceTracker.View.Savings;
using FinanceTracker.View.Settings;
using FinanceTracker.View.Sidebar;
using FinanceTracker.View.TitleBar;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

[Collection("WpfUi")]
public sealed class LocalizationAndSettingsTests
{
    private sealed class InMemorySettingsStore : IUserSettingsStore
    {
        public AppLanguage StoredLanguage { get; set; } = AppLanguage.English;
        public AppCurrency StoredCurrency { get; set; } = AppCurrency.Pln;
        public int SaveCount { get; private set; }
        public int CurrencySaveCount { get; private set; }

        public AppLanguage LoadLanguage() => StoredLanguage;

        public void SaveLanguage(AppLanguage language)
        {
            StoredLanguage = language;
            SaveCount++;
        }

        public AppCurrency LoadCurrency() => StoredCurrency;

        public void SaveCurrency(AppCurrency currency)
        {
            StoredCurrency = currency;
            CurrencySaveCount++;
        }
    }

    private sealed class CapturingDialogService : IDialogService
    {
        public string? LastConfirmTitle { get; private set; }
        public string? LastConfirmMessage { get; private set; }
        public bool ConfirmResult { get; set; } = true;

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

        public bool Confirm(string title, string message)
        {
            LastConfirmTitle = title;
            LastConfirmMessage = message;
            return ConfirmResult;
        }

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5)
        {
            LastConfirmTitle = title;
            LastConfirmMessage = message;
            return ConfirmResult;
        }
    }

    [Fact]
    public void LocalizationCatalog_EnglishAndPolish_HaveCompleteMatchingKeys()
    {
        var declaredKeys = typeof(LocalizationKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(declaredKeys);
        Assert.Equal(declaredKeys, LocalizationCatalog.English.Keys.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(declaredKeys, LocalizationCatalog.Polish.Keys.ToHashSet(StringComparer.Ordinal));

        foreach (string key in declaredKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(LocalizationCatalog.English[key]), $"Empty EN value for {key}");
            Assert.False(string.IsNullOrWhiteSpace(LocalizationCatalog.Polish[key]), $"Empty PL value for {key}");
        }
    }

    [Fact]
    public void SettingsViewModel_DefaultsToEnglish_AndPersistsSwitchToPolish()
    {
        var store = new InMemorySettingsStore();
        var localization = new LocalizationService(store);
        var vm = new SettingsViewModel(localization);

        Assert.Equal(2, vm.AvailableLanguages.Count);
        Assert.Equal(AppLanguage.English, vm.SelectedLanguage.Language);
        Assert.Equal("Settings", localization[LocalizationKeys.SidebarSettings]);

        var polish = vm.AvailableLanguages.Single(l => l.Language == AppLanguage.Polish);
        vm.SelectedLanguage = polish;

        Assert.Equal(AppLanguage.Polish, localization.CurrentLanguage);
        Assert.Equal(AppLanguage.Polish, store.StoredLanguage);
        Assert.Equal(1, store.SaveCount);
        Assert.Equal("Ustawienia", localization[LocalizationKeys.SidebarSettings]);
    }

    [Fact]
    public void JsonUserSettingsStore_PersistsLanguageAndDefaultsToEnglishWhenMissingOrInvalid()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"FinanceTrackerSettingsTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new JsonUserSettingsStore(filePath);
            Assert.Equal(AppLanguage.English, store.LoadLanguage());

            store.SaveLanguage(AppLanguage.Polish);
            Assert.Equal(AppLanguage.Polish, store.LoadLanguage());

            store.SaveLanguage(AppLanguage.English);
            Assert.Equal(AppLanguage.English, store.LoadLanguage());

            File.WriteAllText(filePath, "{ invalid json");
            Assert.Equal(AppLanguage.English, store.LoadLanguage());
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
    public async Task CashFlowViewModel_LanguageSwitch_UpdatesHeadersMonthAndConfirmText()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new CapturingDialogService { ConfirmResult = false };
        var localization = new LocalizationService();
        var vm = new IncomeListVM(repo, dialog, localization);

        await vm.EnsureLoadedAsync();

        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        Assert.Equal("YOUR INCOMES THIS MONTH", vm.HeaderTitle);
        Assert.Equal("TOTAL MONTHLY INCOME", vm.TotalLabel);

        localization.SetLanguage(AppLanguage.Polish);

        Assert.Equal("TWOJE PRZYCHODY W TYM MIESIĄCU", vm.HeaderTitle);
        Assert.Equal("ŁĄCZNE MIESIĘCZNE PRZYCHODY", vm.TotalLabel);
        Assert.Contains(nameof(CashFlowViewModel.HeaderTitle), notified);
        Assert.Contains(nameof(CashFlowViewModel.SelectedMonthDisplay), notified);

        await vm.RemoveCommand.ExecuteAsync(vm.Items[0]);
        Assert.Equal("Usuń kategorię", dialog.LastConfirmTitle);
        Assert.Contains("Usunąć", dialog.LastConfirmMessage);
    }

    [Fact]
    public async Task InvestmentsViewModel_LanguageSwitch_UpdatesChartStatusAndButtonLabel()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 10),
            Type = InvestmentTxType.Deposit,
            AssetClass = AssetClass.Cash,
            Quantity = 1m,
            UnitPrice = 1000m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 11),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 5m,
            UnitPrice = 100m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        var dialog = new CapturingDialogService { ConfirmResult = false };
        var localization = new LocalizationService();
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog, localization: localization);

        await vm.LoadAsync();

        Assert.Equal("Refresh Prices", vm.RefreshButtonLabel);
        Assert.Equal("2 ledger entries loaded", vm.StatusMessage);
        Assert.Contains(vm.AllocationLegend, x => x.Label == "ETFs");
        Assert.Contains(vm.AllocationLegend, x => x.Label == "Cash");

        localization.SetLanguage(AppLanguage.Polish);

        Assert.Equal("Odśwież ceny", vm.RefreshButtonLabel);
        Assert.Equal("Wczytano wpisy w rejestrze: 2", vm.StatusMessage);
        Assert.Contains(vm.AllocationLegend, x => x.Label == "ETF-y");
        Assert.Contains(vm.AllocationLegend, x => x.Label == "Gotówka");

        await vm.DeleteTransactionCommand.ExecuteAsync(vm.LedgerTransactions[0]);
        Assert.Equal("Usuń transakcję", dialog.LastConfirmTitle);
    }

    [Fact]
    public void DialogViewModels_LocalizeTitlesLabelsAndErrors()
    {
        var localization = new LocalizationService();
        localization.SetLanguage(AppLanguage.Polish);

        var txVm = new TransactionEditorViewModel(localization: localization);
        Assert.Equal("Dodaj transakcję", txVm.DialogTitle);
        Assert.Equal("Cena jednostkowa", txVm.PriceLabel);
        Assert.Equal("Pobierz", txVm.FetchButtonLabel);

        txVm.Date = null;
        txVm.SaveCommand.Execute(null);
        Assert.Equal("Wybierz prawidłową datę transakcji.", txVm.ErrorMessage);

        var priceVm = new PriceOverrideViewModel("SPYL.DE", 10m, "EUR", false, localization);
        priceVm.PriceText = "-5";
        priceVm.SaveCommand.Execute(null);
        Assert.Equal("Cena musi być liczbą nieujemną.", priceVm.ErrorMessage);

        var goalVm = new SavingsGoalEditorViewModel(localization: localization);
        Assert.Equal("Nowy cel oszczędnościowy", goalVm.DialogTitle);
        goalVm.SaveCommand.Execute(null);
        Assert.Equal("Wprowadź nazwę celu oszczędnościowego.", goalVm.ErrorMessage);

        var transferVm = new SavingsTransferViewModel(
            SavingsTxType.Deposit,
            new[] { new SavingsTransferTargetOption(1, "Wakacje", 100m) },
            localization: localization);
        Assert.Equal("Wpłać na oszczędności", transferVm.DialogTitle);
        transferVm.Type = SavingsTxType.Withdrawal;
        Assert.Equal("Wypłać z oszczędności", transferVm.DialogTitle);
    }

    [Fact]
    public void Converters_LocalizeValuesAndDatesForActiveLanguage()
    {
        var original = LocalizationService.Current;
        var localization = new LocalizationService();
        LocalizationService.SetCurrent(localization);

        try
        {
            var valueConverter = new LocalizedValueConverter();
            var dateConverter = new LocalizedLastEditedConverter();

            Assert.Equal("Stock", valueConverter.Convert(new object[] { AssetClass.Stock, AppLanguage.English }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("All", valueConverter.Convert(new object[] { "All", AppLanguage.English }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Not edited", dateConverter.Convert(new object[] { null!, AppLanguage.English }, typeof(string), null!, CultureInfo.InvariantCulture));

            localization.SetLanguage(AppLanguage.Polish);

            Assert.Equal("Akcje", valueConverter.Convert(new object[] { AssetClass.Stock, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Kupno", valueConverter.Convert(new object[] { InvestmentTxType.Buy, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Kwartalny", valueConverter.Convert(new object[] { SavingsPeriodType.Quarterly, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Bezterminowy", valueConverter.Convert(new object[] { SavingsPeriodType.Indefinite, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Wypłata", valueConverter.Convert(new object[] { SavingsTxType.Withdrawal, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Wszystkie", valueConverter.Convert(new object[] { "All", AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Na żywo", valueConverter.Convert(new object[] { "Live", AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
            Assert.Equal("Nie edytowano", dateConverter.Convert(new object[] { null!, AppLanguage.Polish }, typeof(string), null!, CultureInfo.InvariantCulture));
        }
        finally
        {
            LocalizationService.SetCurrent(original);
        }
    }

    [Fact]
    public void WpfViews_InstantiateAndSwitchLanguageLive()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            try
            {
                var original = LocalizationService.Current;
                var localization = new LocalizationService();
                LocalizationService.SetCurrent(localization);

                try
                {
                    if (Application.Current is null)
                    {
                        var app = new App();
                        app.InitializeComponent();
                    }

                    var settingsVm = new SettingsViewModel(localization);
                    var sidebar = new SidebarView();
                    var titleBar = new TitleBarView();
                    var settingsView = new SettingsViewUC { DataContext = settingsVm };
                    var dashboardView = new DashboardViewUC();
                    var cashFlowView = new CashFlowViewUC();
                    var savingsView = new SavingsViewUC();
                    var investmentsView = new InvestmentsViewUC();
                    var savingsGoalDialog = new SavingsGoalDialogWindow
                    {
                        DataContext = new SavingsGoalEditorViewModel(localization: localization)
                    };
                    var savingsTransferDialog = new SavingsTransferDialogWindow
                    {
                        DataContext = new SavingsTransferViewModel(
                            SavingsTxType.Deposit,
                            new[] { new SavingsTransferTargetOption(1, "Vacation", 100m) },
                            localization: localization)
                    };
                    var txDialog = new TransactionDialogWindow
                    {
                        DataContext = new TransactionEditorViewModel(localization: localization)
                    };
                    var priceDialog = new PriceOverrideDialogWindow
                    {
                        DataContext = new PriceOverrideViewModel("SPYL.DE", 10m, "EUR", true, localization)
                    };
                    var confirmDialog = new FinanceTracker.View.Dialogs.ConfirmDialogWindow("Title", "Message");

                    var btnSettings = Assert.IsType<Button>(sidebar.FindName("btnSettings"));
                    var btnSavings = Assert.IsType<Button>(sidebar.FindName("btnSavings"));
                    var btnClose = Assert.IsType<Button>(titleBar.FindName("btnClose"));

                    Assert.Equal("Settings", btnSettings.ToolTip);
                    Assert.Equal("Savings", btnSavings.ToolTip);
                    Assert.Equal("Close", btnClose.ToolTip);
                    Assert.Equal("Update Market Price", priceDialog.Title);

                    settingsVm.SelectedLanguage = settingsVm.AvailableLanguages.Single(l => l.Language == AppLanguage.Polish);

                    Assert.Equal("Ustawienia", btnSettings.ToolTip);
                    Assert.Equal("Oszczędności", btnSavings.ToolTip);
                    Assert.Equal("Zamknij", btnClose.ToolTip);
                    Assert.Equal("Zaktualizuj cenę rynkową", priceDialog.Title);
                    Assert.NotNull(settingsView);
                    Assert.NotNull(dashboardView);
                    Assert.NotNull(cashFlowView);
                    Assert.NotNull(savingsView);
                    Assert.NotNull(investmentsView);
                    Assert.NotNull(savingsGoalDialog);
                    Assert.NotNull(savingsTransferDialog);
                    Assert.NotNull(txDialog);
                    Assert.NotNull(confirmDialog);
                }
                finally
                {
                    LocalizationService.SetCurrent(original);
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

    [Fact]
    public void SettingsViewModel_DefaultsToPln_AndPersistsCurrencySwitch()
    {
        var store = new InMemorySettingsStore();
        var localization = new LocalizationService(store);
        var currency = new CurrencyService(store);
        var vm = new SettingsViewModel(localization, currency);

        Assert.Equal(5, vm.AvailableCurrencies.Count);
        Assert.Equal(AppCurrency.Pln, vm.SelectedCurrency.Currency);
        Assert.Equal("zł", currency.Symbol);

        var eur = vm.AvailableCurrencies.Single(c => c.Currency == AppCurrency.Eur);
        vm.SelectedCurrency = eur;

        Assert.Equal(AppCurrency.Eur, currency.CurrentCurrency);
        Assert.Equal("EUR", currency.Code);
        Assert.Equal("€", currency.Symbol);
        Assert.Equal(AppCurrency.Eur, store.StoredCurrency);
        Assert.Equal(1, store.CurrencySaveCount);
    }

    [Fact]
    public void JsonUserSettingsStore_PersistsLanguageAndCurrencyIndependently()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"FinanceTrackerCurrencySettingsTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new JsonUserSettingsStore(filePath);
            Assert.Equal(AppLanguage.English, store.LoadLanguage());
            Assert.Equal(AppCurrency.Pln, store.LoadCurrency());

            store.SaveLanguage(AppLanguage.Polish);
            store.SaveCurrency(AppCurrency.Usd);
            Assert.Equal(AppLanguage.Polish, store.LoadLanguage());
            Assert.Equal(AppCurrency.Usd, store.LoadCurrency());

            store.SaveLanguage(AppLanguage.English);
            Assert.Equal(AppLanguage.English, store.LoadLanguage());
            Assert.Equal(AppCurrency.Usd, store.LoadCurrency());

            store.SaveCurrency(AppCurrency.Gbp);
            Assert.Equal(AppLanguage.English, store.LoadLanguage());
            Assert.Equal(AppCurrency.Gbp, store.LoadCurrency());

            File.WriteAllText(filePath, "{ invalid json");
            Assert.Equal(AppCurrency.Pln, store.LoadCurrency());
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
    public async Task ViewModels_CurrencySwitch_UpdatesSpendingsIncomesSavingsOverviewAndInvestments()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var investmentRepo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        var savingsRepo = new SqliteSavingsRepository(() => new InvestmentsDbContext(options));
        await cashFlowRepo.InitializeAsync();
        await investmentRepo.InitializeAsync();
        await savingsRepo.InitializeAsync();

        var dialog = new CapturingDialogService { ConfirmResult = false };
        var localization = new LocalizationService();
        var currency = new CurrencyService();

        var spendingsVm = new SpendingsListVM(cashFlowRepo, dialog, localization, currency);
        await spendingsVm.EnsureLoadedAsync();
        spendingsVm.Items[0].AmountToAdd = "125.50";
        await spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[0]);

        var incomesVm = new IncomeListVM(cashFlowRepo, dialog, localization, currency);
        await incomesVm.EnsureLoadedAsync();
        await incomesVm.AddCategoryCommand.ExecuteAsync(null);
        incomesVm.Items[0].AmountToAdd = "500";
        await incomesVm.AddValueCommand.ExecuteAsync(incomesVm.Items[0]);

        var goal = await savingsRepo.AddGoalAsync(new SavingsGoal
        {
            Name = "Trip",
            TargetAmount = 1000m,
            PeriodType = SavingsPeriodType.Indefinite
        });
        await savingsRepo.AddTransactionAsync(new SavingsTransaction
        {
            Date = new DateOnly(2026, 6, 10),
            Type = SavingsTxType.Deposit,
            Amount = 250m,
            GoalId = goal.Id
        });

        await investmentRepo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 6, 5),
            Type = InvestmentTxType.Deposit,
            AssetClass = AssetClass.Cash,
            Quantity = 1m,
            UnitPrice = 1000m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        var savingsVm = new SavingsViewModel(savingsRepo, new SavingsCalculator(), dialog, localization, () => new DateOnly(2026, 6, 15), currency);
        await savingsVm.LoadAsync();

        var investmentsVm = new InvestmentsViewModel(investmentRepo, new PortfolioCalculator(), dialog, localization: localization, currency: currency);
        await investmentsVm.LoadAsync();
        investmentsVm.SetAllocationGroupingCommand.Execute(AllocationGroupingMode.Ticker);

        var dashboardVm = new DashboardViewModel(
            cashFlowRepo,
            investmentRepo,
            new OverviewAnalyticsService(new PortfolioCalculator(), new SavingsCalculator()),
            savingsRepo,
            localization,
            () => new DateOnly(2026, 6, 15),
            currency);
        await dashboardVm.LoadAsync();

        var goalDialogVm = new SavingsGoalEditorViewModel(localization: localization, currency: currency);
        var transferDialogVm = new SavingsTransferViewModel(
            SavingsTxType.Deposit,
            new[] { new SavingsTransferTargetOption(goal.Id, goal.Name, 250m) },
            localization: localization,
            currency: currency);

        Assert.Equal("Target Amount (PLN)", goalDialogVm.TargetAmountLabel);
        Assert.Equal("Amount (PLN)", transferDialogVm.AmountLabel);
        Assert.Contains("zł", transferDialogVm.AvailableBalanceHint);
        Assert.Contains("zł", savingsVm.HistoryTransactions[0].SignedAmountDisplay);
        Assert.Contains(investmentsVm.AllocationLegend, x => x.Label == "Cash (PLN)");

        currency.SetCurrency(AppCurrency.Eur);

        await spendingsVm.RemoveCommand.ExecuteAsync(spendingsVm.Items[0]);
        Assert.Contains("€", dialog.LastConfirmMessage);
        Assert.DoesNotContain("zł", dialog.LastConfirmMessage);

        await incomesVm.RemoveCommand.ExecuteAsync(incomesVm.Items[0]);
        Assert.Contains("€", dialog.LastConfirmMessage);

        Assert.Contains("€", savingsVm.HistoryTransactions[0].SignedAmountDisplay);
        Assert.Contains("€", savingsVm.OverallProgressSubtext);
        Assert.Contains("€", savingsVm.MonthlyBreakdownSubtext);

        Assert.Contains("€", dashboardVm.SavingsOverallProgressSubtext);
        Assert.Contains("€", dashboardVm.InvestmentStartSubtext);

        Assert.Contains(investmentsVm.AllocationLegend, x => x.Label == "Cash (EUR)");
        investmentsVm.SetAllocationGroupingCommand.Execute(AllocationGroupingMode.Currency);
        Assert.Contains(investmentsVm.AllocationLegend, x => x.Label == "EUR");

        Assert.Equal("Target Amount (EUR)", goalDialogVm.TargetAmountLabel);
        Assert.Equal("Amount (EUR)", transferDialogVm.AmountLabel);
        Assert.Contains("€", transferDialogVm.AvailableBalanceHint);
    }

    [Fact]
    public void CurrencyAmountConverter_FormatsAllModesForActiveCurrency()
    {
        var originalLoc = LocalizationService.Current;
        var originalCurr = CurrencyService.Current;
        var localization = new LocalizationService();
        var currency = new CurrencyService();
        LocalizationService.SetCurrent(localization);
        CurrencyService.SetCurrent(currency);

        try
        {
            var converter = CurrencyAmountConverter.Instance;
            Assert.Equal("1,250.50 zł", converter.Convert(new object[] { 1250.5m, AppCurrency.Pln, AppLanguage.English }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal("+1,250.50 zł", converter.Convert(new object[] { 1250.5m, AppCurrency.Pln, AppLanguage.English }, typeof(string), CurrencyAmountFormat.Signed, CultureInfo.InvariantCulture));
            Assert.Equal("1,251 zł", converter.Convert(new object[] { 1250.5m, AppCurrency.Pln, AppLanguage.English }, typeof(string), CurrencyAmountFormat.Whole, CultureInfo.InvariantCulture));
            Assert.Equal("-50 zł", converter.Convert(new object[] { -50m, AppCurrency.Pln, AppLanguage.English }, typeof(string), CurrencyAmountFormat.SignedWhole, CultureInfo.InvariantCulture));

            currency.SetCurrency(AppCurrency.Usd);
            Assert.Equal("1,250.50 $", converter.Convert(new object[] { 1250.5m, AppCurrency.Usd, AppLanguage.English }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal("+1,250.50 $", converter.Convert(new object[] { 1250.5m, AppCurrency.Usd, AppLanguage.English }, typeof(string), CurrencyAmountFormat.Signed, CultureInfo.InvariantCulture));

            Assert.Equal(string.Empty, converter.Convert(new object[] { double.NaN }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal(string.Empty, converter.Convert(new object[] { double.PositiveInfinity }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal(string.Empty, converter.Convert(new object[] { float.NegativeInfinity }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal(string.Empty, converter.Convert(new object[] { "not-a-number" }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
            Assert.Equal(string.Empty, converter.Convert(new object[] { string.Empty }, typeof(string), CurrencyAmountFormat.Standard, CultureInfo.InvariantCulture));
        }
        finally
        {
            LocalizationService.SetCurrent(originalLoc);
            CurrencyService.SetCurrent(originalCurr);
        }
    }

    [Fact]
    public void WpfViews_SwitchCurrencyLiveAcrossSettingsCashFlowAndInvestments()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            try
            {
                var originalLoc = LocalizationService.Current;
                var originalCurr = CurrencyService.Current;
                var localization = new LocalizationService();
                var currency = new CurrencyService();
                LocalizationService.SetCurrent(localization);
                CurrencyService.SetCurrent(currency);

                try
                {
                    if (Application.Current is null)
                    {
                        var app = new App();
                        app.InitializeComponent();
                    }

                    using var conn = new SqliteConnection("Data Source=:memory:");
                    conn.Open();
                    var dbOptions = new DbContextOptionsBuilder<InvestmentsDbContext>()
                        .UseSqlite(conn)
                        .Options;
                    var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(dbOptions));
                    var dialog = new CapturingDialogService();

                    var settingsVm = new SettingsViewModel(localization, currency);
                    var spendingsVm = new SpendingsListVM(cashFlowRepo, dialog, localization, currency);
                    spendingsVm.Items.Add(new FinanceTracker.Model.CashFlowEntryModel("Groceries", 320.50m, null, "#2ECC71"));
                    spendingsVm.TotalAmount = 320.50m;

                    var settingsView = new SettingsViewUC { DataContext = settingsVm };
                    var cashFlowView = new CashFlowViewUC { DataContext = spendingsVm };
                    var investmentsView = new InvestmentsViewUC();

                    settingsView.Measure(new Size(800, 600));
                    settingsView.Arrange(new Rect(0, 0, 800, 600));
                    settingsView.UpdateLayout();
                    cashFlowView.Measure(new Size(800, 600));
                    cashFlowView.Arrange(new Rect(0, 0, 800, 600));
                    cashFlowView.UpdateLayout();
                    investmentsView.Measure(new Size(800, 600));
                    investmentsView.Arrange(new Rect(0, 0, 800, 600));
                    investmentsView.UpdateLayout();

                    var currencyCombo = Assert.IsType<ComboBox>(settingsView.FindName("CurrencyComboBox"));
                    Assert.Same(settingsVm.AvailableCurrencies, currencyCombo.ItemsSource);
                    Assert.Equal(5, currencyCombo.Items.Count);

                    var totalBlock = FindVisualChildren<TextBlock>(cashFlowView)
                        .First(tb => tb.Text.Contains("320.50", StringComparison.Ordinal));
                    Assert.Equal("320.50 zł", totalBlock.Text);

                    var totalColumn = FindVisualChildren<DataGrid>(investmentsView)
                        .SelectMany(dg => dg.Columns)
                        .First(c => c.Header is string s && s.StartsWith("TOTAL (", StringComparison.Ordinal));
                    Assert.Equal("TOTAL (PLN)", totalColumn.Header);

                    settingsVm.SelectedCurrency = settingsVm.AvailableCurrencies.Single(c => c.Currency == AppCurrency.Eur);

                    Assert.Equal(AppCurrency.Eur, currency.CurrentCurrency);
                    Assert.Equal("TOTAL (EUR)", totalColumn.Header);
                    Assert.Equal("320.50 €", totalBlock.Text);

                    settingsVm.SelectedCurrency = settingsVm.AvailableCurrencies.Single(c => c.Currency == AppCurrency.Chf);
                    Assert.Equal("TOTAL (CHF)", totalColumn.Header);
                    Assert.Equal("320.50 CHF", totalBlock.Text);
                }
                finally
                {
                    LocalizationService.SetCurrent(originalLoc);
                    CurrencyService.SetCurrent(originalCurr);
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

    [Fact]
    public void CashFlowView_ImportPreviousMonthButton_BindsVisibilityLocalizationAndCommand()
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
                        var app = new App();
                        app.InitializeComponent();
                    }

                    using var conn = new SqliteConnection("Data Source=:memory:");
                    conn.Open();
                    var dbOptions = new DbContextOptionsBuilder<InvestmentsDbContext>()
                        .UseSqlite(conn)
                        .Options;

                    var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(dbOptions));
                    var dialog = new CapturingDialogService();
                    var vm = new SpendingsListVM(repo, dialog, localization);
                    vm.EnsureLoadedAsync().GetAwaiter().GetResult();

                    vm.Items[0].AmountToAdd = "750";
                    vm.AddValueCommand.ExecuteAsync(vm.Items[0]).GetAwaiter().GetResult();

                    var view = new CashFlowViewUC { DataContext = vm };
                    view.Measure(new Size(900, 600));
                    view.Arrange(new Rect(0, 0, 900, 600));
                    view.UpdateLayout();

                    var importButton = Assert.IsType<Button>(view.FindName("ImportPreviousMonthButton"));
                    Assert.Equal(Visibility.Collapsed, importButton.Visibility);
                    Assert.Equal("Import previous month", importButton.Content);

                    vm.NextMonthCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                    view.UpdateLayout();

                    Assert.Equal(Visibility.Visible, importButton.Visibility);

                    localization.SetLanguage(AppLanguage.Polish);
                    view.UpdateLayout();
                    Assert.Equal("Importuj poprzedni miesiąc", importButton.Content);

                    Assert.Same(vm.ImportPreviousMonthCommand, importButton.Command);
                    vm.ImportPreviousMonthCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                    view.UpdateLayout();

                    Assert.Equal(Visibility.Collapsed, importButton.Visibility);
                    Assert.Equal(2, vm.Items.Count);
                    Assert.All(vm.Items, item => Assert.Equal(0m, item.Value));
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

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
