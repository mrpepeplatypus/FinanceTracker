using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FinanceTracker.Converters;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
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

public sealed class LocalizationAndSettingsTests
{
    private sealed class InMemorySettingsStore : IUserSettingsStore
    {
        public AppLanguage StoredLanguage { get; set; } = AppLanguage.English;
        public int SaveCount { get; private set; }

        public AppLanguage LoadLanguage() => StoredLanguage;

        public void SaveLanguage(AppLanguage language)
        {
            StoredLanguage = language;
            SaveCount++;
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
            IReadOnlyDictionary<string, decimal>? heldQuantities = null) =>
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
            new[] { new SavingsTransferTargetOption(null, "Konto ogólne", 100m) },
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
                            new[] { new SavingsTransferTargetOption(null, "General Savings Account", 100m) },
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
}
