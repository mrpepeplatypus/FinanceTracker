using System.Globalization;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Services;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class ViewModelTests
{
    private sealed class StubDialogService : IDialogService
    {
        public InvestmentTransaction? NextTransaction { get; set; }
        public PriceOverrideDialogResult? NextPriceResult { get; set; }
        public bool NextConfirmResult { get; set; } = true;

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null) =>
            Task.FromResult(NextTransaction);

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride) =>
            Task.FromResult(NextPriceResult);

        public Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null) =>
            Task.FromResult<SavingsGoal?>(null);

        public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
            SavingsTxType initialType,
            IReadOnlyList<SavingsTransferTargetOption> targetOptions,
            int? preselectedGoalId = null) =>
            Task.FromResult<SavingsTransaction?>(null);

        public bool Confirm(string title, string message) => NextConfirmResult;

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5) => NextConfirmResult;
    }

    private sealed class StubMarketDataService : IMarketDataService
    {
        public Dictionary<string, MarketQuote> Quotes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<(string Ticker, DateOnly Date), MarketQuote> HistoricalQuotes { get; } = new();
        public int QuoteCallCount { get; private set; }

        public Task<MarketQuote?> GetQuoteAsync(string ticker, CancellationToken cancellationToken = default)
        {
            QuoteCallCount++;
            Quotes.TryGetValue(ticker, out var quote);
            return Task.FromResult(quote);
        }

        public Task<MarketQuote?> GetHistoricalCloseAsync(
            string ticker,
            DateOnly date,
            CancellationToken cancellationToken = default)
        {
            if (HistoricalQuotes.TryGetValue((ticker.Trim().ToUpperInvariant(), date), out var historical))
            {
                return Task.FromResult<MarketQuote?>(historical);
            }

            Quotes.TryGetValue(ticker, out var quote);
            return Task.FromResult(quote);
        }
    }

    private sealed class StubFxRateService : IFxRateService
    {
        public Dictionary<string, decimal> LatestRates { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PLN"] = 1m
        };
        public Dictionary<(string Currency, DateOnly Date), decimal> HistoricalRates { get; } = new();

        public Task<IReadOnlyDictionary<string, decimal>> GetLatestRatesToPlnAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, decimal>>(LatestRates);

        public Task<decimal?> GetRateToPlnAsync(
            string currency,
            DateOnly date,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(currency, "PLN", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<decimal?>(1m);
            }

            if (HistoricalRates.TryGetValue((currency.Trim().ToUpperInvariant(), date), out decimal historical))
            {
                return Task.FromResult<decimal?>(historical);
            }

            return Task.FromResult(LatestRates.TryGetValue(currency, out decimal latest) ? latest : (decimal?)null);
        }
    }

    [Theory]
    [InlineData("123.45", "123.45")]
    [InlineData("123,45", "123.45")]
    [InlineData("1 234,56", "1234.56")]
    [InlineData("1,234.56", "1234.56")]
    [InlineData("1.234,56", "1234.56")]
    public void DecimalInputParser_ParsesInternationalFormats(string raw, string expected)
    {
        Assert.True(DecimalInputParser.TryParse(raw, out decimal parsed));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), parsed);
    }

    [Fact]
    public void TransactionEditorViewModel_PrefillsFxAndRejectsOversell()
    {
        var fxRates = new Dictionary<string, decimal> { ["EUR"] = 4.32m };
        var held = new Dictionary<string, decimal> { ["SPYL.DE"] = 5m };
        var vm = new TransactionEditorViewModel(null, new[] { "SPYL.DE" }, fxRates, held);

        vm.Currency = "EUR";
        Assert.Equal("4.32", vm.ExchangeRateText);

        vm.Type = InvestmentTxType.Sell;
        vm.Ticker = "SPYL.DE";
        vm.QuantityText = "8";
        vm.UnitPriceText = "50";
        vm.SaveCommand.Execute(null);

        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
        Assert.Contains("available quantity is 5", vm.ErrorMessage);

        vm.QuantityText = "5";
        vm.SaveCommand.Execute(null);

        Assert.NotNull(vm.Result);
        Assert.Equal(5m, vm.Result.Quantity);
        Assert.Equal(4.32m, vm.Result.ExchangeRateToPln);
    }

    [Fact]
    public void TransactionEditorViewModel_NullDate_ShowsValidationError()
    {
        var vm = new TransactionEditorViewModel();
        vm.Date = null;
        vm.Ticker = "XTB.WA";
        vm.UnitPriceText = "50";
        vm.SaveCommand.Execute(null);

        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
    }

    [Fact]
    public void PriceOverrideViewModel_ClearOverride_SetsFlag()
    {
        var vm = new PriceOverrideViewModel("spyl.de", 52.5m, "pln", hasExistingOverride: true);
        Assert.True(vm.CanClearOverride);

        bool? closedWith = null;
        vm.RequestClose += ok => closedWith = ok;

        vm.ClearOverrideCommand.Execute(null);

        Assert.True(closedWith);
        Assert.True(vm.ClearedOverride);
        Assert.Null(vm.Result);
    }

    [Fact]
    public async Task InvestmentsViewModel_AddAutoFxAndClearPriceOverride_RecalculatesAndUpdatesDividends()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService();
        var fxService = new StubFxRateService();
        fxService.LatestRates["EUR"] = 4.50m;
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog, fxRateService: fxService);

        await vm.LoadAsync();

        dialog.NextTransaction = new InvestmentTransaction
        {
            Date = new DateOnly(2026, 2, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 10m,
            Currency = "EUR",
            ExchangeRateToPln = 4.20m
        };
        await vm.AddTransactionCommand.ExecuteAsync(null);

        Assert.Single(vm.Holdings);
        Assert.Equal(420m, vm.HoldingsMarketValuePln);

        var savedFx = await repo.GetAllFxRatesAsync();
        Assert.Equal(4.20m, savedFx["EUR"]);

        dialog.NextTransaction = new InvestmentTransaction
        {
            Date = new DateOnly(2026, 3, 1),
            Type = InvestmentTxType.Dividend,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 1m,
            UnitPrice = 50m,
            Tax = 9.5m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };
        await vm.AddTransactionCommand.ExecuteAsync(null);
        Assert.Equal(40.5m, vm.TotalDividendsAndInterestPln);

        await vm.RefreshMarketDataCommand.ExecuteAsync(null);
        Assert.Equal(450m, vm.HoldingsMarketValuePln);

        dialog.NextPriceResult = new PriceOverrideDialogResult(
            new MarketPriceEntry { Ticker = "SPYL.DE", Price = 12m, Currency = "EUR" },
            ClearOverride: false);
        await vm.UpdatePriceCommand.ExecuteAsync(vm.Holdings[0]);
        Assert.Equal(540m, vm.HoldingsMarketValuePln);

        dialog.NextPriceResult = new PriceOverrideDialogResult(null, ClearOverride: true);
        await vm.UpdatePriceCommand.ExecuteAsync(vm.Holdings[0]);
        Assert.Equal(450m, vm.HoldingsMarketValuePln);
    }

    [Fact]
    public async Task CashFlowViewModel_AddValueUndoAndRemove_PersistsToSqlite()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService { NextConfirmResult = true };
        var vm = new IncomeListVM(repo, dialog);

        await vm.EnsureLoadedAsync();
        Assert.Equal(2, vm.Items.Count);

        var first = vm.Items[0];
        first.AmountToAdd = "1 250,50";
        await vm.AddValueCommand.ExecuteAsync(first);

        Assert.Equal(1250.50m, first.Value);
        Assert.Equal(1250.50m, vm.TotalAmount);
        Assert.True(vm.HasChartData);
        Assert.True(first.CanUndo);

        await vm.UndoCommand.ExecuteAsync(first);
        Assert.Equal(0m, first.Value);
        Assert.False(vm.HasChartData);

        await vm.RemoveCommand.ExecuteAsync(first);
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task CashFlowViewModel_ImportPreviousMonth_ImportsListWithoutValuesForIncomesAndSpendings()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService { NextConfirmResult = true };

        var incomesVm = new IncomeListVM(repo, dialog);
        await incomesVm.EnsureLoadedAsync();
        Assert.False(incomesVm.CanImportPreviousMonth);

        incomesVm.Items[0].Name = "Salary";
        incomesVm.Items[0].AmountToAdd = "8500";
        await incomesVm.AddValueCommand.ExecuteAsync(incomesVm.Items[0]);
        incomesVm.Items[1].Name = "Dividends";
        incomesVm.Items[1].AmountToAdd = "450.25";
        await incomesVm.AddValueCommand.ExecuteAsync(incomesVm.Items[1]);
        await incomesVm.CommitChangesCommand.ExecuteAsync(null);

        string firstColor = incomesVm.Items[0].ColorHex;
        string secondColor = incomesVm.Items[1].ColorHex;

        await incomesVm.NextMonthCommand.ExecuteAsync(null);

        Assert.Empty(incomesVm.Items);
        Assert.True(incomesVm.CanImportPreviousMonth);
        Assert.True(incomesVm.ImportPreviousMonthCommand.CanExecute(null));

        await incomesVm.ImportPreviousMonthCommand.ExecuteAsync(null);

        Assert.False(incomesVm.CanImportPreviousMonth);
        Assert.False(incomesVm.ImportPreviousMonthCommand.CanExecute(null));
        Assert.Equal(2, incomesVm.Items.Count);
        Assert.Equal("Salary", incomesVm.Items[0].Name);
        Assert.Equal("Dividends", incomesVm.Items[1].Name);
        Assert.Equal(firstColor, incomesVm.Items[0].ColorHex);
        Assert.Equal(secondColor, incomesVm.Items[1].ColorHex);
        Assert.All(incomesVm.Items, item =>
        {
            Assert.Equal(0m, item.Value);
            Assert.Null(item.LastEdited);
        });
        Assert.Equal(0m, incomesVm.TotalAmount);
        Assert.False(incomesVm.HasChartData);

        await incomesVm.PreviousMonthCommand.ExecuteAsync(null);
        Assert.Equal(8500m, incomesVm.Items[0].Value);
        Assert.Equal(450.25m, incomesVm.Items[1].Value);

        await incomesVm.NextMonthCommand.ExecuteAsync(null);
        Assert.Equal(2, incomesVm.Items.Count);
        Assert.Equal(0m, incomesVm.Items[0].Value);
        Assert.False(incomesVm.CanImportPreviousMonth);

        var spendingsVm = new SpendingsListVM(repo, dialog);
        await spendingsVm.EnsureLoadedAsync();
        await spendingsVm.AddCategoryCommand.ExecuteAsync(null);
        spendingsVm.Items[0].Name = "Rent";
        spendingsVm.Items[0].AmountToAdd = "3200";
        await spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[0]);

        await spendingsVm.NextMonthCommand.ExecuteAsync(null);
        Assert.True(spendingsVm.CanImportPreviousMonth);

        await spendingsVm.ImportPreviousMonthCommand.ExecuteAsync(null);
        var importedSpending = Assert.Single(spendingsVm.Items);
        Assert.Equal("Rent", importedSpending.Name);
        Assert.Equal(0m, importedSpending.Value);
        Assert.Null(importedSpending.LastEdited);
        Assert.False(spendingsVm.CanImportPreviousMonth);
    }

    [Fact]
    public async Task CashFlowViewModel_ImportPreviousMonth_IsolatesKindsAndUpdatesOnListChanges()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService { NextConfirmResult = true };

        var incomesVm = new IncomeListVM(repo, dialog);
        await incomesVm.EnsureLoadedAsync();

        var spendingsVm = new SpendingsListVM(repo, dialog);
        await spendingsVm.EnsureLoadedAsync();
        Assert.Empty(spendingsVm.Items);

        await incomesVm.NextMonthCommand.ExecuteAsync(null);
        await spendingsVm.NextMonthCommand.ExecuteAsync(null);

        Assert.True(incomesVm.CanImportPreviousMonth);
        Assert.False(spendingsVm.CanImportPreviousMonth);

        await incomesVm.NextMonthCommand.ExecuteAsync(null);
        Assert.False(incomesVm.CanImportPreviousMonth);

        await incomesVm.PreviousMonthCommand.ExecuteAsync(null);
        Assert.True(incomesVm.CanImportPreviousMonth);

        await incomesVm.AddCategoryCommand.ExecuteAsync(null);
        Assert.False(incomesVm.CanImportPreviousMonth);

        await incomesVm.RemoveCommand.ExecuteAsync(incomesVm.Items[0]);
        Assert.True(incomesVm.CanImportPreviousMonth);

        incomesVm.ClearInMemoryData();
        Assert.False(incomesVm.CanImportPreviousMonth);
    }

    [Fact]
    public async Task InvestmentsViewModel_EnsureLoaded_AutoRefreshesLivePricesAndRespectsManualOverride()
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
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 12m,
            Currency = "EUR",
            ExchangeRateToPln = 4.20m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 12),
            Type = InvestmentTxType.Buy,
            Ticker = "EDO0136",
            AssetClass = AssetClass.Bond,
            Quantity = 10m,
            UnitPrice = 100m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });
        await repo.UpsertMarketPriceAsync(new MarketPriceEntry
        {
            Ticker = "EDO0136",
            Price = 105m,
            Currency = "PLN",
            IsManualOverride = true
        });

        var marketService = new StubMarketDataService();
        marketService.Quotes["SPYL.DE"] = new MarketQuote("SPYL.DE", 14m, "EUR", AssetClass.Etf, DateTime.UtcNow);
        marketService.Quotes["EDO0136"] = new MarketQuote("EDO0136", 999m, "PLN", AssetClass.Bond, DateTime.UtcNow);

        var fxService = new StubFxRateService();
        fxService.LatestRates["EUR"] = 4.30m;

        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), new StubDialogService(), marketService, fxService);

        await vm.EnsureLoadedAsync();

        var spyl = Assert.Single(vm.Holdings, h => h.Ticker == "SPYL.DE");
        Assert.Equal("Live", spyl.PriceSource);
        Assert.Equal(60.20m, spyl.CurrentPricePln);
        Assert.Equal(602m, spyl.MarketValuePln);
        Assert.Equal(98m, spyl.ProfitLossPln);

        // Manual override on EDO0136 must not be overwritten by live quotes.
        var edo = Assert.Single(vm.Holdings, h => h.Ticker == "EDO0136");
        Assert.Equal("Manual", edo.PriceSource);
        Assert.Equal(105m, edo.CurrentPricePln);
        Assert.Equal(1, marketService.QuoteCallCount);

        // Re-entering the tab within the cooldown skips redundant network calls.
        await vm.EnsureLoadedAsync();
        Assert.Equal(1, marketService.QuoteCallCount);
    }

    [Fact]
    public async Task TransactionEditorViewModel_FetchQuote_PopulatesPriceCurrencyAssetClassAndNbpFx()
    {
        var txDate = new DateOnly(2025, 6, 15);
        var marketService = new StubMarketDataService();
        marketService.HistoricalQuotes[("SPYL.DE", txDate)] =
            new MarketQuote("SPYL.DE", 12.45m, "EUR", AssetClass.Etf, DateTime.UtcNow);

        var fxService = new StubFxRateService();
        fxService.HistoricalRates[("EUR", txDate)] = 4.2750m;

        var vm = new TransactionEditorViewModel(
            existing: null,
            knownTickers: null,
            fxRates: null,
            heldQuantities: null,
            marketDataService: marketService,
            fxRateService: fxService);

        vm.Date = txDate.ToDateTime(TimeOnly.MinValue);
        vm.Ticker = "spyl.de";
        vm.AssetClass = AssetClass.Stock;

        await vm.FetchQuoteCommand.ExecuteAsync(null);

        Assert.False(vm.HasError);
        Assert.Equal("SPYL.DE", vm.Ticker);
        Assert.Equal("EUR", vm.Currency);
        Assert.Equal("12.45", vm.UnitPriceText);
        Assert.Equal("4.275", vm.ExchangeRateText);
        Assert.Equal(AssetClass.Etf, vm.AssetClass);
        Assert.True(vm.HasFetchStatus);
    }

    [Fact]
    public async Task TransactionEditorViewModel_AutoFetchesNbpFxOnCurrencyAndDateChange()
    {
        var date1 = new DateOnly(2025, 6, 10);
        var date2 = new DateOnly(2025, 7, 15);
        var fxService = new StubFxRateService();
        fxService.HistoricalRates[("USD", date1)] = 3.95m;
        fxService.HistoricalRates[("USD", date2)] = 4.12m;

        var vm = new TransactionEditorViewModel(
            existing: null,
            knownTickers: null,
            fxRates: null,
            heldQuantities: null,
            marketDataService: null,
            fxRateService: fxService);

        vm.Date = date1.ToDateTime(TimeOnly.MinValue);
        vm.Currency = "USD";
        await Task.Delay(20);
        Assert.Equal("3.95", vm.ExchangeRateText);

        vm.Date = date2.ToDateTime(TimeOnly.MinValue);
        await Task.Delay(20);
        Assert.Equal("4.12", vm.ExchangeRateText);
    }

    [Fact]
    public async Task MainWindowVM_NavigatesAllViewsAndTogglesSidebar()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var investmentRepo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        var savingsRepo = new SqliteSavingsRepository(() => new InvestmentsDbContext(options));
        var calculator = new PortfolioCalculator();
        var analytics = new OverviewAnalyticsService(calculator);
        var dialog = new StubDialogService();

        var dashboardVm = new DashboardViewModel(cashFlowRepo, investmentRepo, analytics, savingsRepo);
        var incomesVm = new IncomeListVM(cashFlowRepo, dialog);
        var spendingsVm = new SpendingsListVM(cashFlowRepo, dialog);
        var savingsVm = new SavingsViewModel(savingsRepo, new SavingsCalculator(), dialog);
        var investmentsVm = new InvestmentsViewModel(investmentRepo, calculator, dialog);
        var settingsVm = new SettingsViewModel();

        var vm = new MainWindowVM(dashboardVm, incomesVm, spendingsVm, savingsVm, investmentsVm, settingsVm);

        Assert.Same(dashboardVm, vm.CurrentView);
        Assert.True(vm.IsDashboardActive);
        Assert.False(vm.IsIncomesActive);
        Assert.False(vm.IsSpendingsActive);
        Assert.False(vm.IsSavingsActive);
        Assert.False(vm.IsInvestmentsActive);
        Assert.False(vm.IsSettingsActive);
        Assert.False(vm.IsSidebarCollapsed);

        vm.ToggleSidebarCommand.Execute(null);
        Assert.True(vm.IsSidebarCollapsed);
        vm.ToggleSidebarCommand.Execute(null);
        Assert.False(vm.IsSidebarCollapsed);

        vm.ShowIncomesCommand.Execute(null);
        Assert.True(vm.IsIncomesActive);
        Assert.False(vm.IsDashboardActive);

        vm.ShowSpendingsCommand.Execute(null);
        Assert.True(vm.IsSpendingsActive);
        Assert.False(vm.IsIncomesActive);

        vm.ShowSavingsCommand.Execute(null);
        Assert.True(vm.IsSavingsActive);
        Assert.False(vm.IsSpendingsActive);

        vm.ShowInvestmentsCommand.Execute(null);
        Assert.True(vm.IsInvestmentsActive);
        Assert.False(vm.IsSavingsActive);

        vm.ShowSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsActive);
        Assert.False(vm.IsInvestmentsActive);

        vm.ShowDashboardCommand.Execute(null);
        Assert.True(vm.IsDashboardActive);
        Assert.False(vm.IsSettingsActive);
    }

    private sealed class CountingCashFlowRepository : ICashFlowRepository
    {
        private readonly ICashFlowRepository _inner;
        public int SaveCallCount { get; private set; }

        public CountingCashFlowRepository(ICashFlowRepository inner)
        {
            _inner = inner;
        }

        public Task InitializeAsync(CancellationToken cancellationToken = default) =>
            _inner.InitializeAsync(cancellationToken);

        public Task<IReadOnlyList<CashFlowItem>> GetByMonthAsync(CashFlowKind kind, int year, int month, CancellationToken cancellationToken = default) =>
            _inner.GetByMonthAsync(kind, year, month, cancellationToken);

        public Task<IReadOnlyList<CashFlowItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
            _inner.GetAllAsync(cancellationToken);

        public async Task SaveMonthAsync(CashFlowKind kind, int year, int month, IReadOnlyList<CashFlowItem> items, CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            await _inner.SaveMonthAsync(kind, year, month, items, cancellationToken);
        }

        public Task<bool> HasAnyItemsAsync(CancellationToken cancellationToken = default) =>
            _inner.HasAnyItemsAsync(cancellationToken);
    }

    [Fact]
    public async Task CashFlowViewModel_UnchangedCommitSkipsSave_AndMalformedColorRendersSafely()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var innerRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        await innerRepo.InitializeAsync();
        int year = DateTime.Today.Year;
        int month = DateTime.Today.Month;
        await innerRepo.SaveMonthAsync(CashFlowKind.Income, year, month, new[]
        {
            new CashFlowItem { Name = "Job", Value = 4500m, ColorHex = "invalid-hex-color" }
        });

        var countingRepo = new CountingCashFlowRepository(innerRepo);
        var vm = new IncomeListVM(countingRepo, new StubDialogService());
        await vm.EnsureLoadedAsync();

        Assert.True(vm.HasChartData);
        Assert.Single(vm.ChartSeries);
        Assert.Equal(0, countingRepo.SaveCallCount);

        await vm.CommitChangesCommand.ExecuteAsync(null);
        Assert.Equal(0, countingRepo.SaveCallCount);

        vm.Items[0].Name = "Updated Job";
        await vm.CommitChangesCommand.ExecuteAsync(null);
        Assert.Equal(1, countingRepo.SaveCallCount);
    }

    [Fact]
    public async Task CashFlowViewModel_SharePercent_UpdatesOnAddUndoRemoveAndZeroTotal()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService { NextConfirmResult = true };
        var spendingsVm = new SpendingsListVM(repo, dialog);

        await spendingsVm.EnsureLoadedAsync();
        Assert.All(spendingsVm.Items, item => Assert.Equal(0m, item.SharePercent));

        spendingsVm.Items[0].AmountToAdd = "750";
        await spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[0]);
        Assert.Equal(1m, spendingsVm.Items[0].SharePercent);
        Assert.Equal(0m, spendingsVm.Items[1].SharePercent);

        spendingsVm.Items[1].AmountToAdd = "250";
        await spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[1]);
        Assert.Equal(0.75m, spendingsVm.Items[0].SharePercent);
        Assert.Equal(0.25m, spendingsVm.Items[1].SharePercent);

        await spendingsVm.UndoCommand.ExecuteAsync(spendingsVm.Items[1]);
        Assert.Equal(1m, spendingsVm.Items[0].SharePercent);
        Assert.Equal(0m, spendingsVm.Items[1].SharePercent);

        await spendingsVm.RemoveCommand.ExecuteAsync(spendingsVm.Items[0]);
        Assert.Equal(0m, spendingsVm.Items[0].SharePercent);
    }

    [Fact]
    public void ConfirmDialogViewModel_RaisesRequestCloseForConfirmAndCancel()
    {
        var vm = new ConfirmDialogViewModel("Delete", "Confirm delete?");
        bool? closedResult = null;
        vm.RequestClose += ok => closedResult = ok;

        vm.ConfirmCommand.Execute(null);
        Assert.True(closedResult);

        vm.CancelCommand.Execute(null);
        Assert.False(closedResult);
    }
}
