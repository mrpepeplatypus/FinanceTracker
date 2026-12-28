using System.Net;
using System.Net.Http;
using System.Text;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Services;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class InvestmentsWindowTests
{
    private sealed class StubDialogService : IDialogService
    {
        public InvestmentTransaction? NextTransaction { get; set; }
        public PriceOverrideDialogResult? NextPriceResult { get; set; }
        public bool NextConfirmResult { get; set; } = true;
        public string? LastConfirmTitle { get; private set; }
        public string? LastConfirmMessage { get; private set; }
        public InvestmentTransaction? LastEditedInput { get; private set; }
        public IReadOnlyCollection<string>? LastKnownTickers { get; private set; }
        public IReadOnlyDictionary<string, decimal>? LastFxRates { get; private set; }
        public IReadOnlyDictionary<string, decimal>? LastHeldQuantities { get; private set; }
        public (string Ticker, decimal Price, string Currency, bool HasOverride)? LastPriceOverrideInput { get; private set; }

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null)
        {
            LastEditedInput = existing;
            LastKnownTickers = knownTickers;
            LastFxRates = fxRates;
            LastHeldQuantities = heldQuantities;
            return Task.FromResult(NextTransaction);
        }

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride)
        {
            LastPriceOverrideInput = (ticker, currentPrice, currency, hasExistingOverride);
            return Task.FromResult(NextPriceResult);
        }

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
            return NextConfirmResult;
        }

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5)
        {
            LastConfirmTitle = title;
            LastConfirmMessage = message;
            return NextConfirmResult;
        }
    }

    private sealed class StubMarketDataService : IMarketDataService
    {
        public Func<string, Task<MarketQuote?>>? QuoteHandler { get; set; }
        public Func<string, DateOnly, Task<MarketQuote?>>? HistoricalHandler { get; set; }
        public Dictionary<string, MarketQuote> Quotes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<MarketQuote?> GetQuoteAsync(string ticker, CancellationToken cancellationToken = default)
        {
            if (QuoteHandler is not null)
            {
                return QuoteHandler(ticker);
            }

            Quotes.TryGetValue(ticker, out var quote);
            return Task.FromResult(quote);
        }

        public Task<MarketQuote?> GetHistoricalCloseAsync(
            string ticker,
            DateOnly date,
            CancellationToken cancellationToken = default)
        {
            if (HistoricalHandler is not null)
            {
                return HistoricalHandler(ticker, date);
            }

            Quotes.TryGetValue(ticker, out var quote);
            return Task.FromResult(quote);
        }
    }

    private sealed class StubFxRateService : IFxRateService
    {
        public Func<Task<IReadOnlyDictionary<string, decimal>>>? LatestHandler { get; set; }
        public Func<string, DateOnly, Task<decimal?>>? SingleHandler { get; set; }
        public Dictionary<string, decimal> LatestRates { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PLN"] = 1m
        };

        public Task<IReadOnlyDictionary<string, decimal>> GetLatestRatesToPlnAsync(
            CancellationToken cancellationToken = default)
        {
            if (LatestHandler is not null)
            {
                return LatestHandler();
            }

            return Task.FromResult<IReadOnlyDictionary<string, decimal>>(LatestRates);
        }

        public Task<decimal?> GetRateToPlnAsync(
            string currency,
            DateOnly date,
            CancellationToken cancellationToken = default)
        {
            if (SingleHandler is not null)
            {
                return SingleHandler(currency, date);
            }

            if (string.Equals(currency, "PLN", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<decimal?>(1m);
            }

            return Task.FromResult(LatestRates.TryGetValue(currency, out decimal rate) ? rate : (decimal?)null);
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<Uri> RequestedUris { get; } = new();

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
            {
                RequestedUris.Add(request.RequestUri);
            }

            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static async Task<(SqliteConnection Connection, SqliteInvestmentRepository Repository)> CreateInMemoryRepoAsync()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;
        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();
        return (conn, repo);
    }

    [Fact]
    public void InvestmentTransaction_TotalPln_MatchesExpectedFormulaForAllSixTypes()
    {
        var buy = new InvestmentTransaction
        {
            Type = InvestmentTxType.Buy,
            Quantity = 10m,
            UnitPrice = 20m,
            Fee = 5m,
            Tax = 99m, // Buy ignores tax
            ExchangeRateToPln = 4.2m
        };
        Assert.Equal(200m, buy.GrossAmountInCurrency);
        Assert.Equal((200m + 5m) * 4.2m, buy.TotalPln);

        var sell = new InvestmentTransaction
        {
            Type = InvestmentTxType.Sell,
            Quantity = 10m,
            UnitPrice = 30m,
            Fee = 5m,
            Tax = 15m,
            ExchangeRateToPln = 4.5m
        };
        Assert.Equal(300m, sell.GrossAmountInCurrency);
        Assert.Equal((300m - 5m - 15m) * 4.5m, sell.TotalPln);

        var dividend = new InvestmentTransaction
        {
            Type = InvestmentTxType.Dividend,
            Quantity = 1m,
            UnitPrice = 100m,
            Fee = 2m,
            Tax = 19m,
            ExchangeRateToPln = 4.0m
        };
        Assert.Equal(100m, dividend.GrossAmountInCurrency);
        Assert.Equal((100m - 2m - 19m) * 4.0m, dividend.TotalPln);

        var interestZeroQty = new InvestmentTransaction
        {
            Type = InvestmentTxType.Interest,
            Quantity = 0m,
            UnitPrice = 50m,
            Fee = 0m,
            Tax = 9.5m,
            ExchangeRateToPln = 1m
        };
        Assert.Equal(50m, interestZeroQty.GrossAmountInCurrency);
        Assert.Equal(40.5m, interestZeroQty.TotalPln);

        var deposit = new InvestmentTransaction
        {
            Type = InvestmentTxType.Deposit,
            Quantity = 1m,
            UnitPrice = 1000m,
            Fee = 10m,
            ExchangeRateToPln = 4.3m
        };
        Assert.Equal((1000m - 10m) * 4.3m, deposit.TotalPln);

        var withdrawal = new InvestmentTransaction
        {
            Type = InvestmentTxType.Withdrawal,
            Quantity = 1m,
            UnitPrice = 500m,
            Fee = 5m,
            ExchangeRateToPln = 4.3m
        };
        Assert.Equal((500m + 5m) * 4.3m, withdrawal.TotalPln);
    }

    [Fact]
    public void PortfolioCalculator_AccountingIdentityHoldsAcrossAllTransactionTypes()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Deposit, UnitPrice = 20000m, Fee = 20m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 100m, UnitPrice = 12m, Currency = "EUR", ExchangeRateToPln = 4.20m, Fee = 5m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 1, 10), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 50m, UnitPrice = 14m, Currency = "EUR", ExchangeRateToPln = 4.30m, Fee = 3m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 60m, Currency = "PLN", ExchangeRateToPln = 1m, Fee = 0m },
            new InvestmentTransaction { Id = 5, Date = new DateOnly(2026, 3, 1), Type = InvestmentTxType.Dividend, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 500m, Fee = 0m, Tax = 95m },
            new InvestmentTransaction { Id = 6, Date = new DateOnly(2026, 4, 1), Type = InvestmentTxType.Interest, Ticker = "EDO", AssetClass = AssetClass.Bond, Quantity = 1m, UnitPrice = 200m, Fee = 0m, Tax = 38m },
            new InvestmentTransaction { Id = 7, Date = new DateOnly(2026, 5, 1), Type = InvestmentTxType.Sell, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 60m, UnitPrice = 15m, Currency = "EUR", ExchangeRateToPln = 4.40m, Fee = 4m, Tax = 30m },
            new InvestmentTransaction { Id = 8, Date = new DateOnly(2026, 6, 1), Type = InvestmentTxType.Withdrawal, UnitPrice = 3000m, Fee = 15m }
        };

        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["SPYL.DE"] = new MarketPriceEntry { Ticker = "SPYL.DE", Price = 15.5m, Currency = "EUR", IsManualOverride = false },
            ["XTB.WA"] = new MarketPriceEntry { Ticker = "XTB.WA", Price = 72m, Currency = "PLN", IsManualOverride = true }
        };
        var fxRates = new Dictionary<string, decimal> { ["EUR"] = 4.35m };

        var snapshot = calculator.Calculate(txs, prices, fxRates);
        var s = snapshot.Summary;

        Assert.True(s.AvailableCashPln > 0m);
        // Fundamental double-entry identity: Portfolio Value == Net Deposited Capital + Total P/L
        Assert.Equal(s.NetDepositedCapitalPln + s.TotalProfitLossPln, s.TotalPortfolioValuePln, precision: 10);
        Assert.Equal(s.HoldingsMarketValuePln + s.AvailableCashPln, s.TotalPortfolioValuePln, precision: 10);
        Assert.Equal(s.HoldingsMarketValuePln - s.CostBasisPln, s.UnrealizedProfitLossPln, precision: 10);
        Assert.Equal(s.UnrealizedProfitLossPln + s.RealizedProfitLossPln, s.TotalProfitLossPln, precision: 10);
        Assert.Equal(567m, s.TotalDividendsAndInterestPln); // (500-95) + (200-38)

        // Weights across all open holdings must sum to 1.0
        decimal totalWeight = snapshot.Holdings.Sum(h => h.PortfolioWeightPercent);
        Assert.Equal(1m, totalWeight, precision: 12);

        var spyl = Assert.Single(snapshot.Holdings, h => h.Ticker == "SPYL.DE");
        var xtb = Assert.Single(snapshot.Holdings, h => h.Ticker == "XTB.WA");
        Assert.Equal("Live", spyl.PriceSource);
        Assert.Equal("Manual", xtb.PriceSource);
        Assert.Equal(90m, spyl.Quantity);
    }

    [Fact]
    public void PortfolioCalculator_RepeatingDecimalPartialSells_CloseCleanlyWithZeroDust()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Deposit, UnitPrice = 1000m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "AAA", AssetClass = AssetClass.Stock, Quantity = 3m, UnitPrice = 100m, Fee = 1m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 1, 3), Type = InvestmentTxType.Sell, Ticker = "AAA", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 110m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 1, 4), Type = InvestmentTxType.Sell, Ticker = "AAA", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 120m },
            new InvestmentTransaction { Id = 5, Date = new DateOnly(2026, 1, 5), Type = InvestmentTxType.Sell, Ticker = "AAA", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 130m }
        };

        var snapshot = calculator.Calculate(txs, new Dictionary<string, decimal>());

        Assert.Empty(snapshot.Holdings);
        Assert.Equal(0m, snapshot.Summary.CostBasisPln);
        // Total proceeds 360 - total cost 301 = 59 exact
        Assert.Equal(59m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(1059m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(1059m, snapshot.Summary.TotalPortfolioValuePln);
    }

    [Fact]
    public void PortfolioCalculator_ZeroCostGrantAndWorthlessWriteOff_NoDivisionByZero()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Buy, Ticker = "GRANT", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 0m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "BANKRUPT", AssetClass = AssetClass.Stock, Quantity = 5m, UnitPrice = 100m }
        };

        var prices = new Dictionary<string, decimal>
        {
            ["GRANT"] = 25m,
            ["BANKRUPT"] = 0m
        };

        var snapshot = calculator.Calculate(txs, prices);

        var grant = Assert.Single(snapshot.Holdings, h => h.Ticker == "GRANT");
        Assert.Equal(0m, grant.AverageBuyPricePln);
        Assert.Equal(250m, grant.MarketValuePln);
        Assert.Equal(250m, grant.ProfitLossPln);
        Assert.Equal(0m, grant.ProfitLossPercent); // Cost basis is 0, must not divide by zero
        Assert.True(grant.IsProfit);

        var bankrupt = Assert.Single(snapshot.Holdings, h => h.Ticker == "BANKRUPT");
        Assert.Equal(0m, bankrupt.MarketValuePln);
        Assert.Equal(-500m, bankrupt.ProfitLossPln);
        Assert.Equal(-1m, bankrupt.ProfitLossPercent);
        Assert.False(bankrupt.IsProfit);
    }

    [Fact]
    public void PortfolioCalculator_NegativeCash_ClampedToZeroInTotalPortfolioValueAndFlagged()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 50m }
        };

        var snapshot = calculator.Calculate(txs, new Dictionary<string, decimal> { ["XTB.WA"] = 60m });

        Assert.Equal(-500m, snapshot.Summary.AvailableCashPln);
        Assert.True(snapshot.Summary.IsCashNegative);
        Assert.Equal(600m, snapshot.Summary.HoldingsMarketValuePln);
        Assert.Equal(600m, snapshot.Summary.TotalPortfolioValuePln);
        Assert.Equal(100m, snapshot.Summary.UnrealizedProfitLossPln);
    }

    [Fact]
    public void PortfolioCalculator_SellWithoutPriorBuy_IgnoredCleanly()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Sell, Ticker = "GHOST", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 100m }
        };

        var snapshot = calculator.Calculate(txs, new Dictionary<string, decimal>());

        Assert.Empty(snapshot.Holdings);
        Assert.Equal(0m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(0m, snapshot.Summary.RealizedProfitLossPln);
    }

    [Fact]
    public void PortfolioCalculator_LossPosition_SetsNegativeProfitFlagsCorrectly()
    {
        var calculator = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Deposit, UnitPrice = 1000m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "DROP", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 100m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 1, 3), Type = InvestmentTxType.Sell, Ticker = "DROP", AssetClass = AssetClass.Stock, Quantity = 4m, UnitPrice = 80m, Fee = 2m }
        };

        var snapshot = calculator.Calculate(txs, new Dictionary<string, decimal> { ["DROP"] = 75m });

        Assert.False(snapshot.Summary.IsRealizedProfit);
        Assert.False(snapshot.Summary.IsUnrealizedProfit);
        Assert.False(snapshot.Summary.IsProfit);
        Assert.Equal(-82m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(-150m, snapshot.Summary.UnrealizedProfitLossPln);
        Assert.Equal(-232m, snapshot.Summary.TotalProfitLossPln);
    }

    [Theory]
    [InlineData(null, false, false, "0")]
    [InlineData("", false, false, "0")]
    [InlineData("   ", false, false, "0")]
    [InlineData("", true, true, "0")]
    [InlineData("   ", true, true, "0")]
    [InlineData("-42.5", false, true, "-42.5")]
    [InlineData("1\u00A0234,56", false, true, "1234.56")]
    [InlineData("0.00000123", false, true, "0.00000123")]
    [InlineData("abc", false, false, "0")]
    [InlineData("12.34.56", false, false, "0")]
    public void DecimalInputParser_HandlesEdgeCases(string? raw, bool emptyAsZero, bool expectedOk, string expectedValue)
    {
        bool ok = DecimalInputParser.TryParse(raw, out decimal parsed, emptyAsZero);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(decimal.Parse(expectedValue, System.Globalization.CultureInfo.InvariantCulture), parsed);
        }
    }

    [Theory]
    [InlineData("GBp", 8450, 84.50, "GBP")]
    [InlineData("GBX", 1234, 12.34, "GBP")]
    [InlineData("GBP", 84.50, 84.50, "GBP")]
    [InlineData("ZAc", 2500, 25.00, "ZAR")]
    [InlineData("ZAR", 25.00, 25.00, "ZAR")]
    [InlineData("ILA", 1500, 15.00, "ILS")]
    public async Task YahooFinance_NormalizesSubunitCurrenciesWithoutDividingMainUnits(
        string rawCurrency,
        decimal rawPrice,
        decimal expectedPrice,
        string expectedCurrency)
    {
        string payload = $$"""
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "{{rawCurrency}}",
                  "symbol": "TEST",
                  "instrumentType": "EQUITY",
                  "regularMarketPrice": {{rawPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)}}
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        var quote = await service.GetQuoteAsync("TEST");
        Assert.NotNull(quote);
        Assert.Equal(expectedPrice, quote.Price);
        Assert.Equal(expectedCurrency, quote.Currency);
    }

    [Theory]
    [InlineData("ETF", AssetClass.Etf)]
    [InlineData("MUTUALFUND", AssetClass.Etf)]
    [InlineData("EQUITY", AssetClass.Stock)]
    [InlineData("CRYPTOCURRENCY", AssetClass.Crypto)]
    [InlineData("BOND", AssetClass.Bond)]
    [InlineData("CURRENCY", AssetClass.Cash)]
    [InlineData("FUTURE", null)]
    public async Task YahooFinance_MapsAllInstrumentTypes(string instrumentType, AssetClass? expected)
    {
        string payload = $$"""
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "USD",
                  "symbol": "SYM",
                  "instrumentType": "{{instrumentType}}",
                  "regularMarketPrice": 100
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(payload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        var quote = await service.GetQuoteAsync("SYM");
        Assert.NotNull(quote);
        Assert.Equal(expected, quote.SuggestedAssetClass);
    }

    [Fact]
    public async Task YahooFinance_FallsBackToLastCloseThenChartPreviousCloseWhenRegularMarketPriceMissing()
    {
        const string withClose = """
        {
          "chart": {
            "result": [
              {
                "meta": { "currency": "USD", "symbol": "AAA", "chartPreviousClose": 90.0 },
                "timestamp": [1700000000, 1700086400],
                "indicators": { "quote": [ { "close": [95.5, null] } ] }
              }
            ]
          }
        }
        """;
        var service1 = new YahooFinanceMarketDataService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse(withClose))));
        var quote1 = await service1.GetQuoteAsync("AAA");
        Assert.NotNull(quote1);
        Assert.Equal(95.5m, quote1.Price);

        const string prevCloseOnly = """
        {
          "chart": {
            "result": [
              {
                "meta": { "currency": "USD", "symbol": "AAA", "chartPreviousClose": 90.0 }
              }
            ]
          }
        }
        """;
        var service2 = new YahooFinanceMarketDataService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse(prevCloseOnly))));
        var quote2 = await service2.GetQuoteAsync("AAA");
        Assert.NotNull(quote2);
        Assert.Equal(90.0m, quote2.Price);
    }

    [Fact]
    public async Task NbpFxRateService_FallsBackFromTableAToTableB()
    {
        const string tableBPayload = """
        {
          "table": "B",
          "code": "GEL",
          "rates": [
            { "effectiveDate": "2025-06-11", "mid": 1.4123 }
          ]
        }
        """;

        var handler = new StubHttpMessageHandler(req =>
            req.RequestUri!.AbsolutePath.Contains("/rates/A/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : JsonResponse(tableBPayload));

        var service = new NbpFxRateService(new HttpClient(handler));
        decimal? rate = await service.GetRateToPlnAsync("gel", new DateOnly(2025, 6, 15));

        Assert.Equal(1.4123m, rate);
        Assert.Equal(2, handler.RequestedUris.Count);
        Assert.Contains("/rates/A/GEL/", handler.RequestedUris[0].AbsoluteUri);
        Assert.Contains("/rates/B/GEL/", handler.RequestedUris[1].AbsoluteUri);
    }

    [Fact]
    public async Task NbpFxRateService_EmptyOrUnknownCurrency_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var service = new NbpFxRateService(new HttpClient(handler));

        Assert.Null(await service.GetRateToPlnAsync("   ", new DateOnly(2025, 6, 15)));
        Assert.Empty(handler.RequestedUris);

        Assert.Null(await service.GetRateToPlnAsync("XXX", new DateOnly(2025, 6, 15)));
        Assert.Equal(2, handler.RequestedUris.Count);
    }

    [Fact]
    public void TransactionEditorViewModel_UiFlagsUpdateForEveryTransactionType()
    {
        var vm = new TransactionEditorViewModel();

        vm.Type = InvestmentTxType.Buy;
        Assert.True(vm.RequiresTickerAndAsset);
        Assert.True(vm.ShowsQuantity);
        Assert.False(vm.ShowsTax);
        Assert.Equal("Unit Price", vm.PriceLabel);

        vm.Type = InvestmentTxType.Sell;
        Assert.True(vm.RequiresTickerAndAsset);
        Assert.True(vm.ShowsQuantity);
        Assert.True(vm.ShowsTax);
        Assert.Equal("Unit Price", vm.PriceLabel);

        vm.Type = InvestmentTxType.Dividend;
        Assert.True(vm.RequiresTickerAndAsset);
        Assert.False(vm.ShowsQuantity);
        Assert.True(vm.ShowsTax);
        Assert.Equal("Gross Amount", vm.PriceLabel);

        vm.Type = InvestmentTxType.Interest;
        Assert.True(vm.RequiresTickerAndAsset);
        Assert.False(vm.ShowsQuantity);
        Assert.True(vm.ShowsTax);
        Assert.Equal("Gross Amount", vm.PriceLabel);

        vm.Type = InvestmentTxType.Deposit;
        Assert.False(vm.RequiresTickerAndAsset);
        Assert.False(vm.ShowsQuantity);
        Assert.False(vm.ShowsTax);
        Assert.Equal("Amount", vm.PriceLabel);
        Assert.Equal(AssetClass.Cash, vm.AssetClass);

        vm.Type = InvestmentTxType.Withdrawal;
        Assert.False(vm.RequiresTickerAndAsset);
        Assert.False(vm.ShowsQuantity);
        Assert.False(vm.ShowsTax);
        Assert.Equal("Amount", vm.PriceLabel);
        Assert.Equal(AssetClass.Cash, vm.AssetClass);
    }

    [Fact]
    public void TransactionEditorViewModel_ValidatesAllErrorConditions()
    {
        var vm = new TransactionEditorViewModel();

        vm.Type = InvestmentTxType.Buy;
        vm.Ticker = "  ";
        vm.UnitPriceText = "100";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.Ticker = "AAPL";
        vm.QuantityText = "0";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.QuantityText = "1";
        vm.UnitPriceText = "-5";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.Type = InvestmentTxType.Deposit;
        vm.UnitPriceText = "0";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.UnitPriceText = "100";
        vm.FeeText = "-1";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.Type = InvestmentTxType.Sell;
        vm.Ticker = "AAPL";
        vm.QuantityText = "1";
        vm.FeeText = "0";
        vm.TaxText = "-2";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.TaxText = "0";
        vm.Currency = "USD";
        vm.ExchangeRateText = "0";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.ExchangeRateText = "4.05";
        vm.Notes = "  partial profit  ";
        bool? dialogResult = null;
        vm.RequestClose += ok => dialogResult = ok;
        vm.SaveCommand.Execute(null);

        Assert.True(dialogResult);
        Assert.NotNull(vm.Result);
        Assert.Equal("AAPL", vm.Result.Ticker);
        Assert.Equal("USD", vm.Result.Currency);
        Assert.Equal(4.05m, vm.Result.ExchangeRateToPln);
        Assert.Equal("partial profit", vm.Result.Notes);
    }

    [Fact]
    public void TransactionEditorViewModel_EditExistingSell_AddsBackOriginalQuantityForOversellCheck()
    {
        var existingSell = new InvestmentTransaction
        {
            Id = 7,
            Date = new DateOnly(2026, 2, 10),
            Type = InvestmentTxType.Sell,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 4m,
            UnitPrice = 60m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };

        // Currently 6 held + 4 from this sell = 10 max editable sell quantity
        var held = new Dictionary<string, decimal> { ["SPYL.DE"] = 6m };
        var vm = new TransactionEditorViewModel(existingSell, heldQuantities: held);

        Assert.True(vm.IsEditMode);

        vm.QuantityText = "11";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.QuantityText = "10";
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.Result);
        Assert.Equal(7, vm.Result.Id);
        Assert.Equal(10m, vm.Result.Quantity);
    }

    [Fact]
    public void TransactionEditorViewModel_DepositStripsTickerAndTaxOnSave()
    {
        var vm = new TransactionEditorViewModel();
        vm.Type = InvestmentTxType.Sell;
        vm.Ticker = "AAPL";
        vm.TaxText = "25";

        vm.Type = InvestmentTxType.Deposit;
        vm.UnitPriceText = "500";
        vm.FeeText = "";
        vm.SaveCommand.Execute(null);

        Assert.NotNull(vm.Result);
        Assert.Equal(string.Empty, vm.Result.Ticker);
        Assert.Equal(AssetClass.Cash, vm.Result.AssetClass);
        Assert.Equal(1m, vm.Result.Quantity);
        Assert.Equal(0m, vm.Result.Fee);
        Assert.Equal(0m, vm.Result.Tax);
    }

    [Fact]
    public async Task TransactionEditorViewModel_FetchQuoteAndFx_HandleOfflineAndNotFoundErrors()
    {
        var marketService = new StubMarketDataService
        {
            HistoricalHandler = (ticker, _) =>
                ticker == "ERR"
                    ? Task.FromException<MarketQuote?>(new HttpRequestException("offline"))
                    : Task.FromResult<MarketQuote?>(null)
        };
        var fxService = new StubFxRateService
        {
            SingleHandler = (currency, _) =>
                currency == "USD"
                    ? Task.FromException<decimal?>(new HttpRequestException("offline"))
                    : Task.FromResult<decimal?>(null)
        };

        var vm = new TransactionEditorViewModel(marketDataService: marketService, fxRateService: fxService);

        await vm.FetchQuoteCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);

        vm.Ticker = "UNKNOWN";
        await vm.FetchQuoteCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Contains("UNKNOWN", vm.ErrorMessage);

        vm.Ticker = "ERR";
        await vm.FetchQuoteCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Contains("Yahoo", vm.ErrorMessage);

        vm.Currency = "EUR";
        await vm.FetchFxRateCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Contains("EUR", vm.ErrorMessage);

        vm.Currency = "USD";
        await vm.FetchFxRateCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Contains("NBP", vm.ErrorMessage);
    }

    [Fact]
    public void PriceOverrideViewModel_ValidatesPriceAndCancel()
    {
        var vm = new PriceOverrideViewModel("xtb.wa", 70m, "pln", hasExistingOverride: false);
        Assert.Equal("XTB.WA", vm.Ticker);
        Assert.Equal("PLN", vm.Currency);
        Assert.False(vm.CanClearOverride);

        vm.PriceText = "-1";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.PriceText = "0";
        bool? closed = null;
        vm.RequestClose += ok => closed = ok;
        vm.SaveCommand.Execute(null);
        Assert.True(closed);
        Assert.NotNull(vm.Result);
        Assert.Equal(0m, vm.Result.Price);
        Assert.True(vm.Result.IsManualOverride);

        vm.CancelCommand.Execute(null);
        Assert.False(closed);
        Assert.Null(vm.Result);
        Assert.False(vm.ClearedOverride);
    }

    [Fact]
    public async Task InvestmentsViewModel_EditAndDeleteWorkflow_UpdatesHoldingsAndRespectsCancel()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var dialog = new StubDialogService();
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog);
        await vm.LoadAsync();

        dialog.NextTransaction = new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 10),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 60m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };
        await vm.AddTransactionCommand.ExecuteAsync(null);
        Assert.Equal(600m, vm.HoldingsMarketValuePln);

        var added = Assert.Single(vm.LedgerTransactions);
        dialog.NextTransaction = new InvestmentTransaction
        {
            Id = added.Id,
            Date = added.Date,
            Type = added.Type,
            Ticker = added.Ticker,
            AssetClass = added.AssetClass,
            Quantity = 20m,
            UnitPrice = 65m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };
        await vm.EditTransactionCommand.ExecuteAsync(added);

        Assert.Equal(1300m, vm.HoldingsMarketValuePln);
        Assert.Equal(20m, Assert.Single(vm.Holdings).Quantity);

        dialog.NextConfirmResult = false;
        await vm.DeleteTransactionCommand.ExecuteAsync(vm.LedgerTransactions[0]);
        Assert.Single(vm.LedgerTransactions);

        dialog.NextConfirmResult = true;
        await vm.DeleteTransactionCommand.ExecuteAsync(vm.LedgerTransactions[0]);
        Assert.Empty(vm.LedgerTransactions);
        Assert.Empty(vm.Holdings);
        Assert.False(vm.HasHoldings);
        Assert.False(vm.HasTransactions);
        Assert.False(vm.HasAllocation);
    }

    [Fact]
    public async Task InvestmentsViewModel_LedgerFilteringAndSearch_WorksCombinedAndCaseInsensitively()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Deposit,
            UnitPrice = 5000m,
            Currency = "PLN",
            Notes = "Initial transfer"
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 2),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 12m,
            Currency = "EUR",
            ExchangeRateToPln = 4.2m,
            Notes = "Core S&P500"
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 3),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 20m,
            UnitPrice = 70m,
            Currency = "PLN",
            Notes = "Polish broker"
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 2, 1),
            Type = InvestmentTxType.Dividend,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 1m,
            UnitPrice = 100m,
            Currency = "PLN",
            Notes = "Annual div"
        });

        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), new StubDialogService());
        await vm.LoadAsync();

        Assert.True(vm.IsHoldingsTabSelected);
        Assert.False(vm.IsLedgerTabSelected);
        vm.SelectLedgerTabCommand.Execute(null);
        Assert.False(vm.IsHoldingsTabSelected);
        Assert.True(vm.IsLedgerTabSelected);
        vm.SelectHoldingsTabCommand.Execute(null);
        Assert.True(vm.IsHoldingsTabSelected);

        Assert.Equal(4, vm.LedgerTransactions.Count);
        Assert.Equal(new DateOnly(2026, 2, 1), vm.LedgerTransactions[0].Date);

        vm.SelectedLedgerFilter = "Buy";
        Assert.Equal(2, vm.LedgerTransactions.Count);
        Assert.All(vm.LedgerTransactions, tx => Assert.Equal(InvestmentTxType.Buy, tx.Type));

        vm.LedgerSearchQuery = "eur";
        var eurBuy = Assert.Single(vm.LedgerTransactions);
        Assert.Equal("SPYL.DE", eurBuy.Ticker);

        vm.SelectedLedgerFilter = "All";
        vm.LedgerSearchQuery = "annual";
        var divTx = Assert.Single(vm.LedgerTransactions);
        Assert.Equal(InvestmentTxType.Dividend, divTx.Type);

        vm.LedgerSearchQuery = "nonexistent";
        Assert.Empty(vm.LedgerTransactions);
        Assert.False(vm.HasTransactions);
    }

    [Fact]
    public async Task InvestmentsViewModel_AllocationChartGrouping_AssetClassTickerAndCurrency()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Deposit,
            UnitPrice = 5000m,
            Currency = "PLN"
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 2),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 25m,
            UnitPrice = 20m,
            Currency = "EUR",
            ExchangeRateToPln = 4.0m // 2000 PLN
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 3),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 20m,
            UnitPrice = 50m,
            Currency = "PLN",
            ExchangeRateToPln = 1.0m // 1000 PLN
        });
        // Remaining cash: 2000 PLN; Total portfolio: 5000 PLN

        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), new StubDialogService());
        await vm.LoadAsync();

        // AssetClass mode (default): ETFs 2000 (40%), Cash 2000 (40%), Stocks 1000 (20%)
        Assert.True(vm.IsGroupedByAssetClass);
        Assert.Equal(3, vm.AllocationLegend.Count);
        Assert.Equal(1m, vm.AllocationLegend.Sum(x => x.WeightPercent), precision: 12);
        Assert.Equal(2000m, vm.AllocationLegend.Single(x => x.Label == "ETFs").ValuePln);
        Assert.Equal(2000m, vm.AllocationLegend.Single(x => x.Label == "Cash").ValuePln);
        Assert.Equal(1000m, vm.AllocationLegend.Single(x => x.Label == "Stocks").ValuePln);

        // Ticker mode: SPYL.DE 2000, XTB.WA 1000, Cash (PLN) 2000
        vm.SetAllocationGroupingCommand.Execute(AllocationGroupingMode.Ticker);
        Assert.True(vm.IsGroupedByTicker);
        Assert.Equal(3, vm.AllocationLegend.Count);
        Assert.Equal(1m, vm.AllocationLegend.Sum(x => x.WeightPercent), precision: 12);
        Assert.Equal(2000m, vm.AllocationLegend.Single(x => x.Label == "SPYL.DE").ValuePln);
        Assert.Equal(1000m, vm.AllocationLegend.Single(x => x.Label == "XTB.WA").ValuePln);
        Assert.Equal(2000m, vm.AllocationLegend.Single(x => x.Label == "Cash (PLN)").ValuePln);

        // Currency mode: PLN 3000 (1000 XTB + 2000 cash = 60%), EUR 2000 (40%)
        vm.SetAllocationGroupingCommand.Execute(AllocationGroupingMode.Currency);
        Assert.True(vm.IsGroupedByCurrency);
        Assert.Equal(2, vm.AllocationLegend.Count);
        Assert.Equal(1m, vm.AllocationLegend.Sum(x => x.WeightPercent), precision: 12);
        Assert.Equal("PLN", vm.AllocationLegend[0].Label);
        Assert.Equal(3000m, vm.AllocationLegend[0].ValuePln);
        Assert.Equal(0.6m, vm.AllocationLegend[0].WeightPercent);
        Assert.Equal("EUR", vm.AllocationLegend[1].Label);
        Assert.Equal(2000m, vm.AllocationLegend[1].ValuePln);
        Assert.Equal(0.4m, vm.AllocationLegend[1].WeightPercent);
    }

    [Fact]
    public async Task InvestmentsViewModel_RefreshMarketData_HandlesOfflineAndMissingTickersGracefully()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 2),
            Type = InvestmentTxType.Buy,
            Ticker = "EDO0136",
            AssetClass = AssetClass.Bond,
            Quantity = 10m,
            UnitPrice = 100m,
            Currency = "PLN"
        });

        var marketService = new StubMarketDataService
        {
            QuoteHandler = _ => Task.FromResult<MarketQuote?>(null)
        };
        var fxService = new StubFxRateService
        {
            LatestHandler = () => Task.FromException<IReadOnlyDictionary<string, decimal>>(new HttpRequestException("offline"))
        };

        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), new StubDialogService(), marketService, fxService);
        await vm.LoadAsync();
        await vm.RefreshMarketDataCommand.ExecuteAsync(null);

        Assert.False(vm.IsRefreshingMarketData);
        Assert.Contains("EDO0136", vm.StatusMessage);
        Assert.Equal(1000m, vm.HoldingsMarketValuePln);
        Assert.Equal("Last Trade", Assert.Single(vm.Holdings).PriceSource);
    }

    [Fact]
    public void TransactionEditorViewModel_SellOnEmptyPortfolio_IsRejected()
    {
        var vm = new TransactionEditorViewModel(
            existing: null,
            knownTickers: Array.Empty<string>(),
            fxRates: new Dictionary<string, decimal> { ["PLN"] = 1m },
            heldQuantities: new Dictionary<string, decimal>());

        vm.Type = InvestmentTxType.Sell;
        vm.Ticker = "AAPL";
        vm.QuantityText = "10";
        vm.UnitPriceText = "100";
        vm.SaveCommand.Execute(null);

        Assert.Null(vm.Result);
        Assert.True(vm.HasError);
    }

    [Fact]
    public void TransactionEditorViewModel_EditFullCloseSellOnEmptyHoldings_CapsAtOriginalQuantity()
    {
        var existingSell = new InvestmentTransaction
        {
            Id = 9,
            Date = new DateOnly(2026, 3, 1),
            Type = InvestmentTxType.Sell,
            Ticker = "AAPL",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 120m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };

        var vm = new TransactionEditorViewModel(existingSell, heldQuantities: new Dictionary<string, decimal>());

        vm.QuantityText = "12";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.True(vm.HasError);

        vm.QuantityText = "10";
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.Result);
        Assert.Equal(10m, vm.Result.Quantity);
    }

    [Fact]
    public void TransactionEditorViewModel_SwitchingForeignCurrencyToUncached_ClearsStaleFxRate()
    {
        var fxRates = new Dictionary<string, decimal> { ["EUR"] = 4.28m };
        var vm = new TransactionEditorViewModel(fxRates: fxRates);

        vm.Currency = "EUR";
        Assert.Equal("4.28", vm.ExchangeRateText);

        vm.Currency = "CHF";
        Assert.Equal(string.Empty, vm.ExchangeRateText);
    }

    [Fact]
    public async Task TransactionEditorViewModel_FetchMicroCapPrice_PreservesEightDecimalPrecision()
    {
        var marketService = new StubMarketDataService
        {
            HistoricalHandler = (_, _) => Task.FromResult<MarketQuote?>(
                new MarketQuote("SHIB-USD", 0.000025m, "USD", AssetClass.Crypto, DateTime.UtcNow))
        };
        var vm = new TransactionEditorViewModel(marketDataService: marketService);
        vm.Ticker = "SHIB-USD";

        await vm.FetchQuoteCommand.ExecuteAsync(null);

        Assert.True(DecimalInputParser.TryParse(vm.UnitPriceText, out decimal parsed));
        Assert.Equal(0.000025m, parsed);
    }

    [Fact]
    public void PriceOverrideViewModel_IncludesNonDefaultCurrencyInAvailableList()
    {
        var vm = new PriceOverrideViewModel("SHOP.TO", 120m, "cad", hasExistingOverride: false);

        Assert.Equal("CAD", vm.Currency);
        Assert.Contains("CAD", vm.AvailableCurrencies);
    }

    [Fact]
    public async Task InvestmentsViewModel_ManualPriceInUncachedForeignCurrency_FetchesFxAndAppliesOverride()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "AAPL",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 800m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        var fxService = new StubFxRateService();
        fxService.LatestRates["USD"] = 4.00m;
        var dialog = new StubDialogService();
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog, fxRateService: fxService);
        await vm.LoadAsync();

        dialog.NextPriceResult = new PriceOverrideDialogResult(
            new MarketPriceEntry { Ticker = "AAPL", Price = 250m, Currency = "USD", IsManualOverride = true },
            ClearOverride: false);

        await vm.UpdatePriceCommand.ExecuteAsync(vm.Holdings[0]);

        var holding = Assert.Single(vm.Holdings);
        Assert.Equal("Manual", holding.PriceSource);
        Assert.Equal(1000m, holding.CurrentPricePln);
        Assert.Equal(10000m, holding.MarketValuePln);
    }

    [Fact]
    public void PortfolioCalculator_TotalProfitLossPercent_StableAcrossReinvestedProfitsWithdrawalsAndSmallRebuys()
    {
        var calc = new PortfolioCalculator();

        // Deposited 10,000, grew to 15,000, reinvested full 15,000 -> +50% ROI on external capital.
        var reinvested = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Deposit, UnitPrice = 10000m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 100m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Sell, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 150m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 2, 2), Type = InvestmentTxType.Buy, Ticker = "B", AssetClass = AssetClass.Stock, Quantity = 150m, UnitPrice = 100m }
        };
        var reinvestedSnap = calc.Calculate(reinvested, new Dictionary<string, decimal> { ["B"] = 100m });
        Assert.Equal(0.50m, reinvestedSnap.Summary.TotalProfitLossPercent);

        // Deposited 10,000, made +5,000, withdrew 9,900 -> still +50%, not +5000%.
        var withdrawn = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Deposit, UnitPrice = 10000m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 100m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Sell, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 150m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 2, 2), Type = InvestmentTxType.Withdrawal, UnitPrice = 9900m }
        };
        var withdrawnSnap = calc.Calculate(withdrawn, new Dictionary<string, decimal>());
        Assert.Equal(0.50m, withdrawnSnap.Summary.TotalProfitLossPercent);

        // No deposits: 10,000 closed for +2,000, followed by small 500 open position -> +20%, not +400%.
        var smallFollowUp = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 2), Type = InvestmentTxType.Buy, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 100m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Sell, Ticker = "A", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 120m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 2, 2), Type = InvestmentTxType.Buy, Ticker = "B", AssetClass = AssetClass.Stock, Quantity = 5m, UnitPrice = 100m }
        };
        var smallSnap = calc.Calculate(smallFollowUp, new Dictionary<string, decimal> { ["B"] = 100m });
        Assert.Equal(0.20m, smallSnap.Summary.TotalProfitLossPercent);
    }

    [Fact]
    public void PortfolioCalculator_ZeroFxOnForeignTransaction_DoesNotPolluteTxFxFallback()
    {
        var calc = new PortfolioCalculator();
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 1), Type = InvestmentTxType.Buy, Ticker = "AAPL", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 100m, Currency = "USD", ExchangeRateToPln = 4.00m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Dividend, Ticker = "AAPL", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 1m, Currency = "USD", ExchangeRateToPln = 0m }
        };

        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["AAPL"] = new MarketPriceEntry { Ticker = "AAPL", Price = 100m, Currency = "USD" }
        };

        var snap = calc.Calculate(txs, prices, new Dictionary<string, decimal>());
        Assert.Equal(400m, Assert.Single(snap.Holdings).CurrentPricePln);
    }

    [Fact]
    public async Task InvestmentsViewModel_InFlightRefresh_DoesNotOverwriteFreshManualOverride()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 50m,
            Currency = "PLN"
        });

        var gate = new TaskCompletionSource<MarketQuote?>();
        var marketService = new StubMarketDataService { QuoteHandler = _ => gate.Task };
        var dialog = new StubDialogService();
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog, marketDataService: marketService);
        await vm.LoadAsync();

        var refreshTask = vm.RefreshMarketDataCommand.ExecuteAsync(null);

        dialog.NextPriceResult = new PriceOverrideDialogResult(
            new MarketPriceEntry { Ticker = "SPYL.DE", Price = 77m, Currency = "PLN", IsManualOverride = true },
            ClearOverride: false);
        await vm.UpdatePriceCommand.ExecuteAsync(vm.Holdings[0]);

        gate.SetResult(new MarketQuote("SPYL.DE", 60m, "PLN", AssetClass.Etf, DateTime.UtcNow));
        await refreshTask;

        var holding = Assert.Single(vm.Holdings);
        Assert.Equal("Manual", holding.PriceSource);
        Assert.Equal(77m, holding.CurrentPricePln);
    }

    [Fact]
    public async Task InvestmentsViewModel_RefreshWithFxOnlyService_DoesNotReportZeroOfNPrices()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 12m,
            Currency = "EUR",
            ExchangeRateToPln = 4.2m
        });

        var fxService = new StubFxRateService();
        fxService.LatestRates["EUR"] = 4.30m;
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), new StubDialogService(), marketDataService: null, fxRateService: fxService);
        await vm.LoadAsync();
        await vm.RefreshMarketDataCommand.ExecuteAsync(null);

        Assert.DoesNotContain("Prices 0/", vm.StatusMessage);
        Assert.Contains("NBP FX", vm.StatusMessage);
    }

    [Fact]
    public async Task InvestmentsViewModel_DeleteDividendWithTicker_DisplaysAmountInsteadOfQuantityOne()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 6, 1),
            Type = InvestmentTxType.Dividend,
            Ticker = "ORLEN.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 1m,
            UnitPrice = 200m,
            Tax = 38m,
            Currency = "PLN"
        });

        var dialog = new StubDialogService { NextConfirmResult = false };
        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog);
        await vm.LoadAsync();

        await vm.DeleteTransactionCommand.ExecuteAsync(vm.LedgerTransactions[0]);

        Assert.NotNull(dialog.LastConfirmMessage);
        Assert.DoesNotContain("(1)", dialog.LastConfirmMessage);
        Assert.Contains("162", dialog.LastConfirmMessage);
    }

    [Fact]
    public async Task InvestmentsViewModel_EditTransactionTicker_FetchesLiveQuoteForNewTicker()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        var original = await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 10),
            Type = InvestmentTxType.Buy,
            Ticker = "TYPO",
            AssetClass = AssetClass.Etf,
            Quantity = 10m,
            UnitPrice = 50m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        var marketService = new StubMarketDataService();
        marketService.Quotes["SPYL.DE"] = new MarketQuote("SPYL.DE", 62m, "PLN", AssetClass.Etf, DateTime.UtcNow);
        var dialog = new StubDialogService
        {
            NextTransaction = new InvestmentTransaction
            {
                Id = original.Id,
                Date = original.Date,
                Type = InvestmentTxType.Buy,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 10m,
                UnitPrice = 50m,
                Currency = "PLN",
                ExchangeRateToPln = 1m
            }
        };

        var vm = new InvestmentsViewModel(repo, new PortfolioCalculator(), dialog, marketDataService: marketService);
        await vm.LoadAsync();
        await vm.EditTransactionCommand.ExecuteAsync(vm.LedgerTransactions[0]);

        var holding = Assert.Single(vm.Holdings);
        Assert.Equal("SPYL.DE", holding.Ticker);
        Assert.Equal("Live", holding.PriceSource);
        Assert.Equal(62m, holding.CurrentPricePln);
    }

    [Fact]
    public async Task YahooFinance_HistoricalBeforeIpo_ReturnsNullInsteadOfTodaysRegularMarketPrice()
    {
        const string preIpoPayload = """
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "EUR",
                  "symbol": "SPYL.DE",
                  "instrumentType": "ETF",
                  "regularMarketPrice": 15.50
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => JsonResponse(preIpoPayload));
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        MarketQuote? quote = await service.GetHistoricalCloseAsync("SPYL.DE", new DateOnly(2020, 1, 15));

        Assert.Null(quote);
    }

    [Fact]
    public async Task YahooFinanceAndNbp_InvalidJsonResponse_ThrowsHttpRequestExceptionForGracefulHandling()
    {
        var htmlHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>maintenance</html>", Encoding.UTF8, "text/html")
        });

        var yahoo = new YahooFinanceMarketDataService(new HttpClient(htmlHandler));
        await Assert.ThrowsAsync<HttpRequestException>(() => yahoo.GetQuoteAsync("AAPL"));

        var nbp = new NbpFxRateService(new HttpClient(htmlHandler));
        await Assert.ThrowsAsync<HttpRequestException>(() => nbp.GetLatestRatesToPlnAsync());
        await Assert.ThrowsAsync<HttpRequestException>(() => nbp.GetRateToPlnAsync("EUR", new DateOnly(2025, 6, 15)));
    }

    [Fact]
    public void TransactionEditorViewModel_ChronologicalValidation_RejectsBackdatedOversellAndInvalidBuyEdit()
    {
        var buyTx = new InvestmentTransaction
        {
            Id = 1,
            Date = new DateOnly(2026, 6, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "AAPL",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 200m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };
        var sellTx = new InvestmentTransaction
        {
            Id = 2,
            Date = new DateOnly(2026, 9, 1),
            Type = InvestmentTxType.Sell,
            Ticker = "AAPL",
            AssetClass = AssetClass.Stock,
            Quantity = 7m,
            UnitPrice = 220m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        };

        var ledger = new[] { buyTx, sellTx };
        var held = new Dictionary<string, decimal> { ["AAPL"] = 3m };

        var backdatedSellVm = new TransactionEditorViewModel(
            existing: null,
            knownTickers: new[] { "AAPL" },
            fxRates: null,
            heldQuantities: held,
            existingTransactions: ledger);

        backdatedSellVm.Type = InvestmentTxType.Sell;
        backdatedSellVm.Ticker = "AAPL";
        backdatedSellVm.Date = new DateTime(2026, 1, 15);
        backdatedSellVm.QuantityText = "2";
        backdatedSellVm.UnitPriceText = "190";
        backdatedSellVm.SaveCommand.Execute(null);
        Assert.Null(backdatedSellVm.Result);
        Assert.True(backdatedSellVm.HasError);

        backdatedSellVm.Date = new DateTime(2026, 7, 15);
        backdatedSellVm.QuantityText = "4";
        backdatedSellVm.SaveCommand.Execute(null);
        Assert.Null(backdatedSellVm.Result);
        Assert.True(backdatedSellVm.HasError);

        backdatedSellVm.QuantityText = "3";
        backdatedSellVm.SaveCommand.Execute(null);
        Assert.NotNull(backdatedSellVm.Result);

        var editBuyVm = new TransactionEditorViewModel(
            existing: buyTx,
            knownTickers: new[] { "AAPL" },
            fxRates: null,
            heldQuantities: held,
            existingTransactions: ledger);

        editBuyVm.QuantityText = "5";
        editBuyVm.SaveCommand.Execute(null);
        Assert.Null(editBuyVm.Result);
        Assert.True(editBuyVm.HasError);

        editBuyVm.QuantityText = "10";
        editBuyVm.Date = new DateTime(2026, 10, 1);
        editBuyVm.SaveCommand.Execute(null);
        Assert.Null(editBuyVm.Result);
        Assert.True(editBuyVm.HasError);

        editBuyVm.Date = new DateTime(2026, 6, 1);
        editBuyVm.QuantityText = "8";
        editBuyVm.SaveCommand.Execute(null);
        Assert.NotNull(editBuyVm.Result);
        Assert.Equal(8m, editBuyVm.Result.Quantity);
    }

    [Fact]
    public async Task SqliteInvestmentRepository_BatchUpserts_PersistAllPricesAndFxRatesInSingleCall()
    {
        var (conn, repo) = await CreateInMemoryRepoAsync();
        await using var _ = conn;

        await repo.UpsertFxRatesAsync(new[]
        {
            new FxRateEntry { Currency = "eur", RateToPln = 4.25m },
            new FxRateEntry { Currency = "usd", RateToPln = 3.95m }
        });
        await repo.UpsertFxRatesAsync(new[]
        {
            new FxRateEntry { Currency = "EUR", RateToPln = 4.30m },
            new FxRateEntry { Currency = "CHF", RateToPln = 4.55m }
        });

        var fx = await repo.GetAllFxRatesAsync();
        Assert.Equal(4.30m, fx["EUR"]);
        Assert.Equal(3.95m, fx["USD"]);
        Assert.Equal(4.55m, fx["CHF"]);

        await repo.UpsertMarketPricesAsync(new[]
        {
            new MarketPriceEntry { Ticker = "spyl.de", Price = 13.5m, Currency = "eur", IsManualOverride = false },
            new MarketPriceEntry { Ticker = "aapl", Price = 220m, Currency = "usd", IsManualOverride = false }
        });
        await repo.UpsertMarketPricesAsync(new[]
        {
            new MarketPriceEntry { Ticker = "SPYL.DE", Price = 14.0m, Currency = "EUR", IsManualOverride = true }
        });

        var prices = await repo.GetAllMarketPricesAsync();
        Assert.Equal(14.0m, prices["SPYL.DE"].Price);
        Assert.True(prices["SPYL.DE"].IsManualOverride);
        Assert.Equal(220m, prices["AAPL"].Price);
    }
}
