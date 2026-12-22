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
        public IReadOnlyList<FxRateEntry>? NextFxRates { get; set; }
        public bool NextConfirmResult { get; set; } = true;

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null) =>
            Task.FromResult(NextTransaction);

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride) =>
            Task.FromResult(NextPriceResult);

        public Task<IReadOnlyList<FxRateEntry>?> ShowFxRatesDialogAsync(
            IReadOnlyDictionary<string, decimal> currentRates) =>
            Task.FromResult(NextFxRates);

        public bool Confirm(string title, string message) => NextConfirmResult;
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
    public void FxRatesViewModel_ValidatesAndReturnsUpdatedRates()
    {
        var vm = new FxRatesViewModel(new Dictionary<string, decimal> { ["EUR"] = 4.25m });
        var eurRow = vm.Rates.First(r => r.Currency == "EUR");
        eurRow.RateText = "4,35";

        vm.SaveCommand.Execute(null);

        Assert.False(vm.HasError);
        Assert.NotNull(vm.Result);
        var savedEur = Assert.Single(vm.Result, r => r.Currency == "EUR");
        Assert.Equal(4.35m, savedEur.RateToPln);
    }

    [Fact]
    public async Task InvestmentsViewModel_AddFxAndClearPriceOverride_RecalculatesAndUpdatesDividends()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService();
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog);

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

        dialog.NextFxRates = new[] { new FxRateEntry { Currency = "EUR", RateToPln = 4.50m } };
        await vm.ManageFxRatesCommand.ExecuteAsync(null);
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
}
