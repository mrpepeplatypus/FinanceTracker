using System.Net;
using System.Net.Http;
using System.Text;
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

public sealed class PolishBondAndPriceHistoryTests
{
    private readonly PolishTreasuryBondCalculator _bondCalculator = new();

    private sealed class BondAwareDialogStub : IDialogService
    {
        public TransactionDialogResult? NextTransactionOutcome { get; set; }
        public PriceOverrideDialogResult? NextPriceOutcome { get; set; }
        public bool NextConfirm { get; set; } = true;

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null) =>
            Task.FromResult(NextTransactionOutcome?.Transaction);

        public Task<TransactionDialogResult?> ShowInvestmentTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null,
            IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null) =>
            Task.FromResult(NextTransactionOutcome);

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride) =>
            Task.FromResult(NextPriceOutcome);

        public Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null) =>
            Task.FromResult<SavingsGoal?>(null);

        public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
            SavingsTxType initialType,
            IReadOnlyList<SavingsTransferTargetOption> targetOptions,
            int? preselectedGoalId = null) =>
            Task.FromResult<SavingsTransaction?>(null);

        public bool Confirm(string title, string message) => NextConfirm;

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5) => NextConfirm;
    }

    private sealed class RecordingMarketDataService : IMarketDataService
    {
        public List<string> LiveQuoteRequests { get; } = new();
        public List<(string Ticker, DateOnly From, DateOnly To)> SeriesRequests { get; } = new();
        public Dictionary<string, MarketQuote> Quotes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IReadOnlyList<MarketPriceHistoryEntry>> Series { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<MarketQuote?> GetQuoteAsync(string ticker, CancellationToken cancellationToken = default)
        {
            LiveQuoteRequests.Add(ticker);
            Quotes.TryGetValue(ticker, out MarketQuote? quote);
            return Task.FromResult(quote);
        }

        public Task<MarketQuote?> GetHistoricalCloseAsync(
            string ticker,
            DateOnly date,
            CancellationToken cancellationToken = default)
        {
            LiveQuoteRequests.Add(ticker);
            Quotes.TryGetValue(ticker, out MarketQuote? quote);
            return Task.FromResult(quote);
        }

        public Task<IReadOnlyList<MarketPriceHistoryEntry>> GetHistoricalSeriesAsync(
            string ticker,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            SeriesRequests.Add((ticker, fromDate, toDate));
            if (Series.TryGetValue(ticker, out var entries))
            {
                return Task.FromResult(entries);
            }

            return Task.FromResult<IReadOnlyList<MarketPriceHistoryEntry>>(Array.Empty<MarketPriceHistoryEntry>());
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    [Theory]
    [InlineData("EDO0136", PolishBondType.Edo, 1, 2036, 10)]
    [InlineData("coi0330", PolishBondType.Coi, 3, 2030, 4)]
    [InlineData(" TOS0529 ", PolishBondType.Tos, 5, 2029, 3)]
    [InlineData("ROR1227", PolishBondType.Ror, 12, 2027, 1)]
    public void TryParseTicker_ValidPolishBondSymbols_ParsesTypeTenorAndMaturity(
        string raw,
        PolishBondType expectedType,
        int expectedMonth,
        int expectedYear,
        int expectedTenor)
    {
        bool parsedOk = _bondCalculator.TryParseTicker(raw, out ParsedPolishBond? bond);

        Assert.True(parsedOk);
        Assert.NotNull(bond);
        Assert.Equal(expectedType, bond.Type);
        Assert.Equal(expectedMonth, bond.MaturityMonth);
        Assert.Equal(expectedYear, bond.MaturityYear);
        Assert.Equal(expectedTenor, bond.TenorYears);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AAPL")]
    [InlineData("SPYL.DE")]
    [InlineData("EDO")]
    [InlineData("EDO0036")]
    [InlineData("EDO1336")]
    [InlineData("EDO01360")]
    [InlineData("OBL0330")]
    public void TryParseTicker_InvalidOrNonBondSymbols_ReturnsFalse(string? raw)
    {
        Assert.False(_bondCalculator.IsPolishTreasuryBond(raw));
        Assert.False(_bondCalculator.TryParseTicker(raw, out ParsedPolishBond? bond));
        Assert.Null(bond);
    }

    [Fact]
    public void PolishBondCalculator_Edo_CompoundsAnnuallyAppliesProRataAndFloorsDeflation()
    {
        Assert.True(_bondCalculator.TryParseTicker("EDO0136", out ParsedPolishBond? edo));
        var purchaseDate = new DateOnly(2026, 1, 15);
        var terms = new PolishBondTermsEntry
        {
            Ticker = "EDO0136",
            FirstYearRatePercent = 6.55m,
            ReferenceOrCpiPercent = 4.00m,
            MarginPercent = 2.00m
        };

        Assert.Equal(100.00m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, purchaseDate, terms));
        Assert.Equal(100.00m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, purchaseDate.AddDays(-5), terms));

        Assert.Equal(106.55m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2027, 1, 15), terms));
        Assert.Equal(112.94m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2028, 1, 15), terms));

        // Year 3 spans 2028-02-29 (366 days): 183 elapsed days accrue round(112.94 * 0.06 * 183 / 366, 2) = 3.39.
        Assert.Equal(116.33m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2028, 7, 16), terms));

        // Negative CPI must floor at 0% and still accrue the 2.00% margin in year 2.
        var deflationTerms = new PolishBondTermsEntry
        {
            Ticker = "EDO0136",
            FirstYearRatePercent = 6.00m,
            ReferenceOrCpiPercent = -2.50m,
            MarginPercent = 2.00m
        };
        Assert.Equal(108.12m, _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2028, 1, 15), deflationTerms));

        decimal atMaturity = _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2036, 1, 15), terms);
        decimal afterMaturity = _bondCalculator.CalculateUnitValuePln(edo!, purchaseDate, new DateOnly(2038, 6, 1), terms);
        Assert.Equal(atMaturity, afterMaturity);
        Assert.True(atMaturity > 175m);
    }

    [Fact]
    public void PolishBondCalculator_CoiTosAndRor_FollowRespectiveCompoundingAndCouponPayoutRules()
    {
        Assert.True(_bondCalculator.TryParseTicker("COI0330", out ParsedPolishBond? coi));
        var coiPurchase = new DateOnly(2026, 3, 1);
        var coiTerms = new PolishBondTermsEntry
        {
            Ticker = "COI0330",
            FirstYearRatePercent = 6.00m,
            ReferenceOrCpiPercent = 3.50m,
            MarginPercent = 1.50m
        };

        Assert.Equal(103.01m, _bondCalculator.CalculateUnitValuePln(coi!, coiPurchase, new DateOnly(2026, 8, 31), coiTerms));
        // Annual COI coupons pay out on each anniversary, resetting dirty unit value to 100 PLN.
        Assert.Equal(100.00m, _bondCalculator.CalculateUnitValuePln(coi!, coiPurchase, new DateOnly(2027, 3, 1), coiTerms));
        Assert.Equal(102.50m, _bondCalculator.CalculateUnitValuePln(coi!, coiPurchase, new DateOnly(2027, 8, 31), coiTerms));
        Assert.Equal(100.00m, _bondCalculator.CalculateUnitValuePln(coi!, coiPurchase, new DateOnly(2030, 3, 1), coiTerms));

        Assert.True(_bondCalculator.TryParseTicker("TOS0529", out ParsedPolishBond? tos));
        var tosPurchase = new DateOnly(2026, 5, 10);
        var tosTerms = new PolishBondTermsEntry
        {
            Ticker = "TOS0529",
            FirstYearRatePercent = 6.00m
        };
        Assert.Equal(106.00m, _bondCalculator.CalculateUnitValuePln(tos!, tosPurchase, new DateOnly(2027, 5, 10), tosTerms));
        Assert.Equal(112.36m, _bondCalculator.CalculateUnitValuePln(tos!, tosPurchase, new DateOnly(2028, 5, 10), tosTerms));
        Assert.Equal(119.10m, _bondCalculator.CalculateUnitValuePln(tos!, tosPurchase, new DateOnly(2029, 5, 10), tosTerms));
        Assert.Equal(119.10m, _bondCalculator.CalculateUnitValuePln(tos!, tosPurchase, new DateOnly(2030, 5, 10), tosTerms));

        Assert.True(_bondCalculator.TryParseTicker("ROR0427", out ParsedPolishBond? ror));
        var rorPurchase = new DateOnly(2026, 4, 1);
        var rorTerms = new PolishBondTermsEntry
        {
            Ticker = "ROR0427",
            FirstYearRatePercent = 6.00m,
            ReferenceOrCpiPercent = 4.80m,
            MarginPercent = 0m
        };
        Assert.Equal(100.25m, _bondCalculator.CalculateUnitValuePln(ror!, rorPurchase, new DateOnly(2026, 4, 16), rorTerms));
        Assert.Equal(100.00m, _bondCalculator.CalculateUnitValuePln(ror!, rorPurchase, new DateOnly(2026, 5, 1), rorTerms));
        Assert.Equal(100.20m, _bondCalculator.CalculateUnitValuePln(ror!, rorPurchase, new DateOnly(2026, 6, 16), rorTerms));
    }

    [Fact]
    public void PortfolioCalculator_FifoBondLotsAndManualOverride_ComputesExactLotAccrualAndHonorsOverride()
    {
        var valuationDate = new DateOnly(2027, 1, 15);
        var calculator = new PortfolioCalculator(_bondCalculator, () => valuationDate);

        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2025, 1, 15), Type = InvestmentTxType.Buy, Ticker = "EDO0135", AssetClass = AssetClass.Bond, Quantity = 10m, UnitPrice = 100m, Currency = "PLN" },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 15), Type = InvestmentTxType.Buy, Ticker = "EDO0135", AssetClass = AssetClass.Bond, Quantity = 10m, UnitPrice = 100m, Currency = "PLN" },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 6, 1), Type = InvestmentTxType.Sell, Ticker = "EDO0135", AssetClass = AssetClass.Bond, Quantity = 6m, UnitPrice = 106m, Currency = "PLN" }
        };

        var bondTerms = new Dictionary<string, PolishBondTermsEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["EDO0135"] = new PolishBondTermsEntry
            {
                Ticker = "EDO0135",
                FirstYearRatePercent = 6.00m,
                ReferenceOrCpiPercent = 3.00m,
                MarginPercent = 2.00m
            }
        };

        // FIFO leaves 4 units from 2025-01-15 (2 years: 100 -> 106 -> 111.30) and 10 units from 2026-01-15 (1 year: 100 -> 106.00).
        var accruedSnapshot = calculator.Calculate(
            txs,
            new Dictionary<string, MarketPriceEntry>(),
            new Dictionary<string, decimal>(),
            bondTerms,
            valuationDate);

        var holding = Assert.Single(accruedSnapshot.Holdings);
        Assert.Equal(14m, holding.Quantity);
        Assert.Equal("Bond Accrual", holding.PriceSource);
        decimal expectedMarketValue = (4m * 111.30m) + (10m * 106.00m);
        Assert.Equal(expectedMarketValue, holding.MarketValuePln);
        Assert.Equal(expectedMarketValue - 1400m, holding.ProfitLossPln);

        // Manual override takes precedence over automatic bond accrual when explicitly set.
        var manualPrices = new Dictionary<string, MarketPriceEntry>
        {
            ["EDO0135"] = new MarketPriceEntry
            {
                Ticker = "EDO0135",
                Price = 115m,
                Currency = "PLN",
                IsManualOverride = true
            }
        };
        var manualSnapshot = calculator.Calculate(
            txs,
            manualPrices,
            new Dictionary<string, decimal>(),
            bondTerms,
            valuationDate);

        var manualHolding = Assert.Single(manualSnapshot.Holdings);
        Assert.Equal("Manual", manualHolding.PriceSource);
        Assert.Equal(115m, manualHolding.CurrentPricePln);
        Assert.Equal(1610m, manualHolding.MarketValuePln);
    }

    [Fact]
    public async Task SqliteRepositoryAndResetService_PersistDeduplicateAndClearPriceHistoryAndBondTerms()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();

        await repo.UpsertMarketPriceHistoryAsync(new[]
        {
            new MarketPriceHistoryEntry { Ticker = "spyl.de", PriceDate = new DateOnly(2026, 2, 28), ClosePrice = 13.10m, Currency = "eur" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 1, 31), ClosePrice = 12.20m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 2, 28), ClosePrice = 13.25m, Currency = "EUR" }
        });

        await repo.UpsertMarketPriceHistoryAsync(new[]
        {
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 1, 31), ClosePrice = 12.40m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 1, 31), ClosePrice = 225.50m, Currency = "USD" }
        });

        var allHistory = await repo.GetAllMarketPriceHistoryAsync();
        Assert.Equal(3, allHistory.Count);

        var spylHistory = await repo.GetAllMarketPriceHistoryAsync("spyl.de");
        Assert.Equal(2, spylHistory.Count);
        Assert.Equal(new DateOnly(2026, 1, 31), spylHistory[0].PriceDate);
        Assert.Equal(12.40m, spylHistory[0].ClosePrice);
        Assert.Equal(new DateOnly(2026, 2, 28), spylHistory[1].PriceDate);
        Assert.Equal(13.25m, spylHistory[1].ClosePrice);

        await repo.UpsertPolishBondTermsAsync(new PolishBondTermsEntry
        {
            Ticker = "edo0136",
            FirstYearRatePercent = 6.55m,
            MarginPercent = 2.00m,
            ReferenceOrCpiPercent = 3.60m
        });
        await repo.UpsertPolishBondTermsAsync(new PolishBondTermsEntry
        {
            Ticker = "EDO0136",
            FirstYearRatePercent = 6.80m,
            MarginPercent = 2.00m,
            ReferenceOrCpiPercent = 4.10m
        });

        var savedTerms = await repo.GetAllPolishBondTermsAsync();
        Assert.Single(savedTerms);
        Assert.Equal(6.80m, savedTerms["EDO0136"].FirstYearRatePercent);
        Assert.Equal(4.10m, savedTerms["EDO0136"].ReferenceOrCpiPercent);

        var resetService = new SqliteAppDataResetService(() => new InvestmentsDbContext(options));
        await resetService.ClearAllDataAsync();

        Assert.Empty(await repo.GetAllMarketPriceHistoryAsync());
        Assert.Empty(await repo.GetAllPolishBondTermsAsync());
    }

    [Fact]
    public async Task YahooFinance_GetHistoricalSeriesAsync_ParsesDailyClosesAndNormalizesSubunitCurrency()
    {
        long day1 = new DateTimeOffset(2026, 3, 2, 16, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long day2 = new DateTimeOffset(2026, 3, 3, 16, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long day3 = new DateTimeOffset(2026, 3, 4, 16, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        string payload = $$"""
        {
          "chart": {
            "result": [
              {
                "meta": {
                  "currency": "GBp",
                  "symbol": "VWRL.L",
                  "gmtoffset": 0
                },
                "timestamp": [{{day1}}, {{day2}}, {{day3}}],
                "indicators": {
                  "quote": [
                    {
                      "close": [10250, null, 10475]
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        });
        var service = new YahooFinanceMarketDataService(new HttpClient(handler));

        var series = await service.GetHistoricalSeriesAsync(
            "vwrl.l",
            new DateOnly(2026, 3, 1),
            new DateOnly(2026, 3, 5));

        Assert.Equal(2, series.Count);
        Assert.Equal("VWRL.L", series[0].Ticker);
        Assert.Equal(new DateOnly(2026, 3, 2), series[0].PriceDate);
        Assert.Equal(102.50m, series[0].ClosePrice);
        Assert.Equal("GBP", series[0].Currency);
        Assert.Equal(new DateOnly(2026, 3, 4), series[1].PriceDate);
        Assert.Equal(104.75m, series[1].ClosePrice);
    }

    [Fact]
    public void OverviewAnalyticsService_UsesHistoricalClosesAndBondAccrualAcrossAllPeriodsWhilePreservingIdentity()
    {
        var today = new DateOnly(2026, 12, 20);
        var portfolioCalc = new PortfolioCalculator(_bondCalculator, () => today);
        var analytics = new OverviewAnalyticsService(portfolioCalc);

        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 10),
                Type = InvestmentTxType.Deposit,
                UnitPrice = 20000m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 10),
                Type = InvestmentTxType.Buy,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 100m,
                UnitPrice = 10m,
                Currency = "EUR",
                ExchangeRateToPln = 4.00m
            },
            new InvestmentTransaction
            {
                Id = 3,
                Date = new DateOnly(2026, 1, 10),
                Type = InvestmentTxType.Buy,
                Ticker = "EDO0136",
                AssetClass = AssetClass.Bond,
                Quantity = 100m,
                UnitPrice = 100m,
                Currency = "PLN",
                ExchangeRateToPln = 1m
            }
        };

        var priceHistory = new[]
        {
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 1, 30), ClosePrice = 11.00m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 2, 27), ClosePrice = 9.00m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 10, 30), ClosePrice = 12.50m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 11, 10), ClosePrice = 13.00m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 11, 28), ClosePrice = 14.00m, Currency = "EUR" }
        };

        var currentPrices = new Dictionary<string, MarketPriceEntry>
        {
            ["SPYL.DE"] = new MarketPriceEntry { Ticker = "SPYL.DE", Price = 15.00m, Currency = "EUR" }
        };
        var currentFx = new Dictionary<string, decimal> { ["EUR"] = 4.00m };
        var bondTerms = new Dictionary<string, PolishBondTermsEntry>
        {
            ["EDO0136"] = new PolishBondTermsEntry
            {
                Ticker = "EDO0136",
                FirstYearRatePercent = 6.55m,
                ReferenceOrCpiPercent = 3.50m,
                MarginPercent = 2.00m
            }
        };

        foreach (OverviewPeriod period in Enum.GetValues<OverviewPeriod>())
        {
            var snap = analytics.BuildSnapshot(
                Array.Empty<CashFlowItem>(),
                txs,
                currentPrices,
                currentFx,
                period,
                2026,
                today,
                priceHistory: priceHistory,
                bondTerms: bondTerms).Investments;

            Assert.Equal(
                snap.EndValuePln,
                snap.StartValuePln + snap.PeriodNetContributionsPln + snap.PeriodProfitLossPln,
                precision: 10);
        }

        // All-Time checkpoints must reflect Jan rally -> Feb market dip rather than flat 20,000 PLN cost basis.
        var allTimePoints = analytics.BuildSnapshot(
            Array.Empty<CashFlowItem>(),
            txs,
            currentPrices,
            currentFx,
            OverviewPeriod.AllTime,
            2026,
            today,
            priceHistory: priceHistory,
            bondTerms: bondTerms).Investments.HistoryPoints;

        var janPoint = Assert.Single(allTimePoints, p => p.Date == new DateOnly(2026, 1, 31));
        var febPoint = Assert.Single(allTimePoints, p => p.Date == new DateOnly(2026, 2, 28));
        // Jan 31 reflects SPYL at 11 EUR (+400 PLN) plus EDO accrual; Feb 28 reflects SPYL dip to 9 EUR (-400 PLN).
        Assert.True(janPoint.ValuePln > 20430m);
        Assert.True(febPoint.ValuePln < 19700m);

        var novSnap = analytics.BuildSnapshot(
            Array.Empty<CashFlowItem>(),
            txs,
            currentPrices,
            currentFx,
            OverviewPeriod.Month,
            2026,
            today,
            selectedMonth: new DateOnly(2026, 11, 1),
            priceHistory: priceHistory,
            bondTerms: bondTerms).Investments;

        Assert.Equal(0m, novSnap.PeriodNetContributionsPln);
        Assert.True(novSnap.PeriodProfitLossPln > 600m);
        Assert.Equal(4, novSnap.HistoryPoints.Count);
        Assert.True(novSnap.HistoryPoints[1].ValuePln > novSnap.HistoryPoints[0].ValuePln);
        Assert.True(novSnap.HistoryPoints[2].ValuePln > novSnap.HistoryPoints[1].ValuePln);
    }

    [Fact]
    public async Task TransactionEditorAndViewModels_PolishBondAndPriceHistoryEndToEndWorkflow()
    {
        var localization = new LocalizationService();

        using var editorVm = new TransactionEditorViewModel(
            localization: localization,
            bondCalculator: _bondCalculator);

        Assert.False(editorVm.ShowPolishBondSection);
        editorVm.Ticker = "edo0136";
        editorVm.Date = new DateTime(2026, 1, 15);
        editorVm.QuantityText = "25";

        Assert.True(editorVm.IsPolishTreasuryBond);
        Assert.True(editorVm.ShowPolishBondSection);
        Assert.True(editorVm.ShowsBondVariableIndex);
        Assert.True(editorVm.ShowsBondMargin);
        Assert.Equal(AssetClass.Bond, editorVm.AssetClass);
        Assert.Equal("PLN", editorVm.Currency);
        Assert.Equal("100", editorVm.UnitPriceText);
        Assert.True(editorVm.CanFetchQuote);

        await editorVm.FetchQuoteCommand.ExecuteAsync(null);
        Assert.False(editorVm.HasError);
        Assert.True(editorVm.HasFetchStatus);
        Assert.Contains("EDO0136", editorVm.FetchStatusMessage);

        editorVm.BondFirstYearRateText = "invalid";
        editorVm.SaveCommand.Execute(null);
        Assert.True(editorVm.HasError);
        Assert.Null(editorVm.Result);

        editorVm.BondFirstYearRateText = "6.80";
        editorVm.BondIndexRateText = "4.20";
        editorVm.BondMarginText = "2.00";
        editorVm.SaveCommand.Execute(null);

        Assert.False(editorVm.HasError);
        Assert.NotNull(editorVm.Result);
        Assert.NotNull(editorVm.BondTermsResult);
        Assert.Equal("EDO0136", editorVm.BondTermsResult.Ticker);
        Assert.Equal(6.80m, editorVm.BondTermsResult.FirstYearRatePercent);
        Assert.Equal(4.20m, editorVm.BondTermsResult.ReferenceOrCpiPercent);

        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var investmentRepo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await cashFlowRepo.InitializeAsync();
        await investmentRepo.InitializeAsync();

        var today = new DateOnly(2026, 12, 30);
        var marketService = new RecordingMarketDataService();
        marketService.Quotes["XTB.WA"] = new MarketQuote(
            "XTB.WA",
            75m,
            "PLN",
            AssetClass.Stock,
            new DateTime(2026, 12, 30, 15, 0, 0, DateTimeKind.Utc));
        marketService.Series["XTB.WA"] = new[]
        {
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 1, 30), ClosePrice = 62m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 6, 30), ClosePrice = 68m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 11, 30), ClosePrice = 72m, Currency = "PLN" }
        };

        var portfolioCalc = new PortfolioCalculator(_bondCalculator, () => today);
        var dialog = new BondAwareDialogStub();
        var investmentsVm = new InvestmentsViewModel(
            investmentRepo,
            portfolioCalc,
            dialog,
            marketService,
            fxRateService: null,
            localization: localization,
            bondCalculator: _bondCalculator);

        await investmentsVm.LoadAsync();

        dialog.NextTransactionOutcome = new TransactionDialogResult(editorVm.Result, editorVm.BondTermsResult);
        await investmentsVm.AddTransactionCommand.ExecuteAsync(null);

        dialog.NextTransactionOutcome = new TransactionDialogResult(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 15),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 20m,
            UnitPrice = 60m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });
        await investmentsVm.AddTransactionCommand.ExecuteAsync(null);

        await investmentsVm.RefreshMarketDataCommand.ExecuteAsync(null);

        Assert.DoesNotContain("EDO0136", marketService.LiveQuoteRequests, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(marketService.SeriesRequests, r => string.Equals(r.Ticker, "EDO0136", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("XTB.WA", marketService.LiveQuoteRequests, StringComparer.OrdinalIgnoreCase);

        var edoHolding = Assert.Single(investmentsVm.Holdings, h => h.Ticker == "EDO0136");
        Assert.Equal("Bond Accrual", edoHolding.PriceSource);
        Assert.True(edoHolding.CurrentPricePln > 106m);

        var persistedHistory = await investmentRepo.GetAllMarketPriceHistoryAsync("XTB.WA");
        Assert.Equal(4, persistedHistory.Count);

        var analytics = new OverviewAnalyticsService(portfolioCalc);
        var dashboardVm = new DashboardViewModel(
            cashFlowRepo,
            investmentRepo,
            analytics,
            localization: localization,
            todayProvider: () => today,
            marketDataService: marketService,
            bondCalculator: _bondCalculator);

        await dashboardVm.LoadAsync();

        // In December Month view, StartValuePln (Nov 30) reflects XTB @ 72 PLN (1,440) + EDO accrued (>2,645), not Jan cost basis (3,700).
        Assert.True(dashboardVm.InvestmentStartValuePln > 4080m);
        Assert.Equal(investmentsVm.TotalPortfolioValuePln, dashboardVm.CurrentPortfolioValuePln);
    }
}

