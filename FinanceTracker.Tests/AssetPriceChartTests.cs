using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.View.Behaviors;
using FinanceTracker.View.Charts;
using FinanceTracker.ViewModel;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class AssetPriceChartTests
{
    private readonly PolishTreasuryBondCalculator _bondCalculator = new();

    private sealed class CapturingDialogService : IDialogService
    {
        public InvestmentTransaction? LastEdited { get; private set; }
        public TransactionDialogResult? NextOutcome { get; set; }

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null)
        {
            LastEdited = existing;
            return Task.FromResult(NextOutcome?.Transaction);
        }

        public Task<TransactionDialogResult?> ShowInvestmentTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null,
            IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
        {
            LastEdited = existing;
            return Task.FromResult(NextOutcome);
        }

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

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5) => true;
    }

    [Theory]
    [InlineData("EDO0136", AssetClass.Bond, "PLN", "PL")]
    [InlineData("COI0330", AssetClass.Bond, "PLN", "PL")]
    [InlineData("XTB.WA", AssetClass.Stock, "PLN", "PL")]
    [InlineData("SPYL.DE", AssetClass.Etf, "EUR", "DE")]
    [InlineData("VWRL.L", AssetClass.Etf, "GBP", "UK")]
    [InlineData("MC.PA", AssetClass.Stock, "EUR", "FR")]
    [InlineData("ASML.AS", AssetClass.Stock, "EUR", "NL")]
    [InlineData("NESN.SW", AssetClass.Stock, "CHF", "CH")]
    [InlineData("SHOP.TO", AssetClass.Stock, "CAD", "CA")]
    [InlineData("7203.T", AssetClass.Stock, "JPY", "JP")]
    [InlineData("AAPL", AssetClass.Stock, "USD", "US")]
    [InlineData("BTC-USD", AssetClass.Crypto, "USD", "GLOBAL")]
    public void AssetCountryResolver_ResolvesExpectedCountryCodes(
        string ticker,
        AssetClass assetClass,
        string currency,
        string expectedCountry)
    {
        string actual = AssetCountryResolver.ResolveCountryCode(ticker, assetClass, currency, _bondCalculator);
        Assert.Equal(expectedCountry, actual);
    }

    [Fact]
    public void AssetPriceChartService_FiltersStocksCountriesBondsAndAverageWithExactBuyMarkers()
    {
        var today = new DateOnly(2026, 12, 30);
        var service = new AssetPriceChartService(_bondCalculator);

        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 10), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 60m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 5, 10), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 5m, UnitPrice = 70m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 2, 1), Type = InvestmentTxType.Buy, Ticker = "ORLEN.WA", AssetClass = AssetClass.Stock, Quantity = 20m, UnitPrice = 55m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 1, 15), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 10m, UnitPrice = 12m, Currency = "EUR", ExchangeRateToPln = 4.20m },
            new InvestmentTransaction { Id = 5, Date = new DateOnly(2026, 3, 1), Type = InvestmentTxType.Buy, Ticker = "AAPL", AssetClass = AssetClass.Stock, Quantity = 2m, UnitPrice = 200m, Currency = "USD", ExchangeRateToPln = 4.00m },
            new InvestmentTransaction { Id = 6, Date = new DateOnly(2026, 1, 10), Type = InvestmentTxType.Buy, Ticker = "EDO0136", AssetClass = AssetClass.Bond, Quantity = 10m, UnitPrice = 100m, Currency = "PLN", ExchangeRateToPln = 1m }
        };

        var history = new[]
        {
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 1, 10), ClosePrice = 61m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 5, 10), ClosePrice = 72m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 6, 15), ClosePrice = 14m, Currency = "EUR" }
        };

        var currentPrices = new Dictionary<string, MarketPriceEntry>
        {
            ["XTB.WA"] = new MarketPriceEntry { Ticker = "XTB.WA", Price = 78m, Currency = "PLN" },
            ["ORLEN.WA"] = new MarketPriceEntry { Ticker = "ORLEN.WA", Price = 62m, Currency = "PLN" },
            ["SPYL.DE"] = new MarketPriceEntry { Ticker = "SPYL.DE", Price = 15m, Currency = "EUR" },
            ["AAPL"] = new MarketPriceEntry { Ticker = "AAPL", Price = 230m, Currency = "USD" }
        };
        var fxRates = new Dictionary<string, decimal> { ["EUR"] = 4.30m, ["USD"] = 4.00m };

        var allStocks = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.AllStocks, null, null, today);

        Assert.True(allStocks.HasPortfolioAssets);
        Assert.Equal(4, allStocks.VisibleSeries.Count);
        Assert.Equal(5, allStocks.CandidateSeries.Count);
        Assert.Contains(allStocks.CandidateSeries, s => s.IsAverageSeries);

        // XTB.WA buy markers must sit on the plotted line at both buy dates.
        var xtbSeries = Assert.Single(allStocks.VisibleSeries, s => s.Ticker == "XTB.WA");
        Assert.Equal(2, xtbSeries.BuyMarkers.Count);
        foreach (var marker in xtbSeries.BuyMarkers)
        {
            var pointOnLine = Assert.Single(xtbSeries.Points, p => p.DateIndex == marker.DateIndex);
            Assert.Equal(pointOnLine.PricePln, marker.ChartLinePricePln);
        }

        // Country filter: Poland selects only XTB.WA and ORLEN.WA (2 lines); Germany selects SPYL.DE.
        var polandStocks = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.ByCountry, "PL", null, today);
        Assert.Equal("PL", polandStocks.EffectiveCountryCode);
        Assert.Equal(new[] { "ORLEN.WA", "XTB.WA" }, polandStocks.VisibleSeries.Select(s => s.Ticker).ToArray());

        var germanyStocks = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.ByCountry, "DE", null, today);
        Assert.Equal("SPYL.DE", Assert.Single(germanyStocks.VisibleSeries).Ticker);

        // Bonds filter selects only EDO0136 with accrued interest above 100 PLN.
        var bonds = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.BondsOnly, null, null, today);
        var edoSeries = Assert.Single(bonds.VisibleSeries);
        Assert.Equal("EDO0136", edoSeries.Ticker);
        Assert.Equal(100m, edoSeries.Points[0].PricePln);
        Assert.True(edoSeries.Points[^1].PricePln > 106m);

        // Average filter defaults to the single Average line carrying all 6 buy markers, and supports custom 3-line overlay.
        var averageOnly = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.AverageAll, null, null, today);
        var avgSeries = Assert.Single(averageOnly.VisibleSeries);
        Assert.True(avgSeries.IsAverageSeries);
        Assert.Equal(6, avgSeries.BuyMarkers.Count);

        var threeLines = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.AverageAll, null,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { AssetPriceChartService.AverageSeriesKey, "AAPL", "EDO0136" },
            today);
        Assert.Equal(3, threeLines.VisibleSeries.Count);
    }

    [Fact]
    public void AssetPriceChartService_AverageOfEverything_AvoidsMidTimelinePurchaseDrop()
    {
        var today = new DateOnly(2026, 12, 30);
        var service = new AssetPriceChartService(_bondCalculator);

        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 10), Type = InvestmentTxType.Buy, Ticker = "AAPL", AssetClass = AssetClass.Stock, Quantity = 1m, UnitPrice = 200m, Currency = "USD", ExchangeRateToPln = 4.00m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 7, 1), Type = InvestmentTxType.Buy, Ticker = "EDO0136", AssetClass = AssetClass.Bond, Quantity = 10m, UnitPrice = 100m, Currency = "PLN", ExchangeRateToPln = 1m }
        };
        var history = new[]
        {
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 6, 30), ClosePrice = 215m, Currency = "USD" },
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 7, 2), ClosePrice = 216m, Currency = "USD" }
        };
        var currentPrices = new Dictionary<string, MarketPriceEntry>
        {
            ["AAPL"] = new MarketPriceEntry { Ticker = "AAPL", Price = 225m, Currency = "USD" }
        };
        var fxRates = new Dictionary<string, decimal> { ["USD"] = 4.00m };

        var snap = service.BuildSnapshot(
            txs, history, currentPrices, fxRates, null,
            AssetPriceFilterMode.AverageAll, null, null, today);

        var avgSeries = Assert.Single(snap.VisibleSeries);
        // Basket starts at (800 + 100) / 2 = 450 PLN and rises monotonically without crashing when EDO0136 is bought on Jul 1.
        Assert.Equal(450m, avgSeries.Points[0].PricePln);
        for (int i = 1; i < avgSeries.Points.Count; i++)
        {
            Assert.True(avgSeries.Points[i].PricePln >= avgSeries.Points[i - 1].PricePln);
        }

        Assert.True(avgSeries.Points[^1].PricePln > 501m);
    }

    [Fact]
    public async Task InvestmentsViewModel_PriceChartFiltersMultiLineToggleZoomPanAndBuyMarkerClick_WorkEndToEnd()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();

        var xtbBuy = await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 15),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 60m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 3, 10),
            Type = InvestmentTxType.Buy,
            Ticker = "SPYL.DE",
            AssetClass = AssetClass.Etf,
            Quantity = 20m,
            UnitPrice = 12m,
            Currency = "EUR",
            ExchangeRateToPln = 4.20m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 4, 5),
            Type = InvestmentTxType.Buy,
            Ticker = "AAPL",
            AssetClass = AssetClass.Stock,
            Quantity = 3m,
            UnitPrice = 200m,
            Currency = "USD",
            ExchangeRateToPln = 4.00m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 15),
            Type = InvestmentTxType.Buy,
            Ticker = "EDO0136",
            AssetClass = AssetClass.Bond,
            Quantity = 15m,
            UnitPrice = 100m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        await repo.UpsertMarketPriceHistoryAsync(new[]
        {
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 1, 15), ClosePrice = 60m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 6, 15), ClosePrice = 70m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 11, 20), ClosePrice = 75m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 12, 10), ClosePrice = 78m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "SPYL.DE", PriceDate = new DateOnly(2026, 6, 15), ClosePrice = 13.5m, Currency = "EUR" },
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 10, 15), ClosePrice = 220m, Currency = "USD" }
        });

        var today = new DateOnly(2026, 12, 30);
        var localization = new LocalizationService();
        var dialog = new CapturingDialogService();
        var vm = new InvestmentsViewModel(
            repo,
            new PortfolioCalculator(_bondCalculator, () => today),
            dialog,
            localization: localization,
            bondCalculator: _bondCalculator,
            priceChartService: new AssetPriceChartService(_bondCalculator),
            todayProvider: () => today);

        await vm.LoadAsync();

        Assert.True(vm.HasPriceChartData);
        Assert.True(vm.IsPriceFilterAllStocks);
        Assert.Equal(3, vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>().Count());
        Assert.Equal(3, vm.AssetPriceSeries.OfType<ScatterSeries<BuyMarkerChartPoint, PlusBadgeGeometry>>().Count());

        // Toggle off AAPL and toggle on Average to display 3 custom lines on one chart.
        vm.TogglePriceChartSeriesCommand.Execute("AAPL");
        vm.TogglePriceChartSeriesCommand.Execute(AssetPriceChartService.AverageSeriesKey);
        Assert.Equal(3, vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>().Count());

        // Switch through Country, Bonds, and Average filter modes.
        vm.SetPriceChartFilterCommand.Execute(AssetPriceFilterMode.ByCountry);
        Assert.True(vm.IsPriceFilterByCountry);
        Assert.True(vm.ShowPriceCountrySelector);
        Assert.Equal(3, vm.AvailablePriceCountries.Count);
        vm.SelectedPriceCountry = vm.AvailablePriceCountries.Single(c => c.CountryCode == "PL");
        Assert.Single(vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>());

        vm.SetPriceChartFilterCommand.Execute(AssetPriceFilterMode.BondsOnly);
        Assert.True(vm.IsPriceFilterBondsOnly);
        var bondLine = Assert.Single(vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>());
        Assert.Equal("EDO0136", bondLine.Name);

        vm.SetPriceChartFilterCommand.Execute(AssetPriceFilterMode.AverageAll);
        Assert.True(vm.IsPriceFilterAverageAll);
        Assert.Single(vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>());

        // Zoom preset, Zoom In, Pan Left, Zoom Out, and Reset.
        double fullMin = vm.AssetPriceXAxes[0].MinLimit!.Value;
        double fullMax = vm.AssetPriceXAxes[0].MaxLimit!.Value;
        Assert.True(vm.IsZoomAll);
        Assert.True(vm.CanZoomInPriceChart);
        Assert.False(vm.CanZoomOutPriceChart);

        vm.SetPriceChartZoomPresetCommand.Execute(PriceChartZoomPreset.ThreeMonths);
        Assert.True(vm.IsZoom3M);
        double threeMonthMin = vm.AssetPriceXAxes[0].MinLimit!.Value;
        Assert.True(threeMonthMin > fullMin);
        Assert.True(vm.CanZoomOutPriceChart);
        Assert.True(vm.CanPanPriceChartLeft);

        vm.ZoomInPriceChartCommand.Execute(null);
        double zoomedInSpan = vm.AssetPriceXAxes[0].MaxLimit!.Value - vm.AssetPriceXAxes[0].MinLimit!.Value;
        Assert.True(zoomedInSpan < (fullMax - threeMonthMin));

        double beforePanMin = vm.AssetPriceXAxes[0].MinLimit!.Value;
        vm.PanPriceChartLeftCommand.Execute(null);
        Assert.True(vm.AssetPriceXAxes[0].MinLimit!.Value < beforePanMin);
        Assert.True(vm.CanPanPriceChartRight);

        vm.ZoomOutPriceChartCommand.Execute(null);
        double afterZoomOutSpan = vm.AssetPriceXAxes[0].MaxLimit!.Value - vm.AssetPriceXAxes[0].MinLimit!.Value;
        Assert.True(afterZoomOutSpan > zoomedInSpan);

        vm.ResetPriceChartZoomCommand.Execute(null);
        Assert.True(vm.IsZoomAll);
        Assert.Equal(fullMin, vm.AssetPriceXAxes[0].MinLimit!.Value);
        Assert.Equal(fullMax, vm.AssetPriceXAxes[0].MaxLimit!.Value);

        // Same-day buys (XTB.WA + EDO0136 on 2026-01-15) collapse into one '+' badge on the Average line.
        var avgScatter = Assert.Single(vm.AssetPriceSeries.OfType<ScatterSeries<BuyMarkerChartPoint, PlusBadgeGeometry>>());
        var jan15AvgMarker = Assert.Single(avgScatter.Values!, m => m.Date == new DateOnly(2026, 1, 15));
        Assert.Equal(2, jan15AvgMarker.BuyCountOnDate);
        Assert.Contains("XTB.WA", jan15AvgMarker.Ticker);
        Assert.Contains("EDO0136", jan15AvgMarker.Ticker);

        // Switch to All Stocks and click XTB.WA's dedicated '+' marker to inspect and edit that exact transaction.
        vm.SetPriceChartFilterCommand.Execute(AssetPriceFilterMode.AllStocks);
        var xtbMarker = vm.AssetPriceSeries
            .OfType<ScatterSeries<BuyMarkerChartPoint, PlusBadgeGeometry>>()
            .SelectMany(s => s.Values!)
            .First(m => m.TransactionId == xtbBuy.Id);
        vm.InspectChartPointsCommand.Execute(xtbMarker);

        Assert.True(vm.HasSelectedBuyMarker);
        Assert.Equal(xtbBuy.Id, vm.SelectedBuyMarker!.TransactionId);
        Assert.Contains("XTB.WA", vm.SelectedBuyMarker.SummaryText);

        await vm.EditSelectedBuyMarkerCommand.ExecuteAsync(null);
        Assert.NotNull(dialog.LastEdited);
        Assert.Equal(xtbBuy.Id, dialog.LastEdited.Id);

        vm.DismissSelectedBuyMarkerCommand.Execute(null);
        Assert.False(vm.HasSelectedBuyMarker);

        vm.SetPriceChartFilterCommand.Execute(AssetPriceFilterMode.AverageAll);
        localization.SetLanguage(AppLanguage.Polish);
        Assert.Contains(vm.AvailablePriceCountries, c => c.DisplayLabel.StartsWith("Polska", StringComparison.Ordinal));
        Assert.Equal("Średnia (wszystkie aktywa)", vm.AssetPriceSeries.OfType<LineSeries<ObservablePoint>>().Single().Name);
    }

    [Fact]
    public async Task InvestmentsViewModel_HoverRangePercentageAndCursorZoom_ComputeExactValues()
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
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 100m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });
        await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 10),
            Type = InvestmentTxType.Buy,
            Ticker = "CDR.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 5m,
            UnitPrice = 200m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        await repo.UpsertMarketPriceHistoryAsync(new[]
        {
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 1, 10), ClosePrice = 100m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 4, 10), ClosePrice = 125m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 8, 10), ClosePrice = 80m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "CDR.WA", PriceDate = new DateOnly(2026, 1, 10), ClosePrice = 200m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "CDR.WA", PriceDate = new DateOnly(2026, 4, 10), ClosePrice = 180m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "CDR.WA", PriceDate = new DateOnly(2026, 8, 10), ClosePrice = 160m, Currency = "PLN" }
        });

        var today = new DateOnly(2026, 12, 30);
        var localization = new LocalizationService();
        var vm = new InvestmentsViewModel(
            repo,
            new PortfolioCalculator(_bondCalculator, () => today),
            new CapturingDialogService(),
            localization: localization,
            bondCalculator: _bondCalculator,
            priceChartService: new AssetPriceChartService(_bondCalculator),
            todayProvider: () => today);

        await vm.LoadAsync();

        // Hovering index 0 populates exact prices for both stocks on 2026-01-10.
        vm.HoverDateIndexCommand.Execute(0);
        Assert.True(vm.HasHoveredPricePoint);
        Assert.Equal("2026-01-10", vm.HoveredDateText);
        Assert.Equal(2, vm.HoveredSeriesPrices.Count);
        Assert.Contains(vm.HoveredSeriesPrices, p => p.Label == "XTB.WA" && p.FormattedPrice.Contains("100"));
        Assert.Contains(vm.HoveredSeriesPrices, p => p.Label == "CDR.WA" && p.FormattedPrice.Contains("200"));

        vm.HoverDateIndexCommand.Execute(null);
        Assert.False(vm.HasHoveredPricePoint);

        // Find date indices for 2026-01-10, 2026-04-10, and 2026-08-10 via timeline hover.
        int janIdx = 0;
        int aprIdx = -1;
        int augIdx = -1;
        int maxIdx = (int)Math.Round(vm.AssetPriceXAxes[0].MaxLimit!.Value - 0.35);
        for (int i = 0; i <= maxIdx; i++)
        {
            vm.HoverDateIndexCommand.Execute(i);
            if (vm.HoveredDateText == "2026-04-10")
            {
                aprIdx = i;
            }
            else if (vm.HoveredDateText == "2026-08-10")
            {
                augIdx = i;
            }
        }

        Assert.True(aprIdx > janIdx);
        Assert.True(augIdx > aprIdx);

        // Dragging across Jan 10 -> Apr 10: XTB +25%, CDR -10%, average positive -> overall positive banner.
        vm.MeasureRangeCommand.Execute(new PriceChartRangeRequest(janIdx, aprIdx));
        Assert.True(vm.HasRangeMeasurement);
        Assert.True(vm.IsRangeMeasurementPositive);
        var xtbDelta = Assert.Single(vm.RangeMeasurementItems, i => i.Label == "XTB.WA");
        var cdrDelta = Assert.Single(vm.RangeMeasurementItems, i => i.Label == "CDR.WA");
        Assert.Equal(0.25m, xtbDelta.ChangePercent);
        Assert.Equal(-0.10m, cdrDelta.ChangePercent);
        Assert.True(xtbDelta.IsPositive);
        Assert.False(cdrDelta.IsPositive);

        // Reverse right-to-left drag (Aug 10 -> Apr 10) still evaluates chronologically Apr 10 -> Aug 10 (both down).
        vm.MeasureRangeCommand.Execute(new PriceChartRangeRequest(augIdx, aprIdx));
        Assert.True(vm.HasRangeMeasurement);
        Assert.False(vm.IsRangeMeasurementPositive);
        var xtbDrop = Assert.Single(vm.RangeMeasurementItems, i => i.Label == "XTB.WA");
        Assert.Equal(-45m / 125m, xtbDrop.ChangePercent);

        // Cursor-anchored Ctrl+Scroll zoom in narrows the visible range and clears any active range overlay.
        double fullSpan = vm.AssetPriceXAxes[0].MaxLimit!.Value - vm.AssetPriceXAxes[0].MinLimit!.Value;
        vm.ZoomAtPointCommand.Execute(new PriceChartZoomRequest(120, 0.5));
        double zoomedSpan = vm.AssetPriceXAxes[0].MaxLimit!.Value - vm.AssetPriceXAxes[0].MinLimit!.Value;
        Assert.True(zoomedSpan < fullSpan);
        Assert.False(vm.HasRangeMeasurement);

        // Ctrl+Scroll zoom out widens back out toward full range.
        vm.ZoomAtPointCommand.Execute(new PriceChartZoomRequest(-120, 0.5));
        double widenedSpan = vm.AssetPriceXAxes[0].MaxLimit!.Value - vm.AssetPriceXAxes[0].MinLimit!.Value;
        Assert.True(widenedSpan > zoomedSpan);
        Assert.False(vm.HasHoveredPricePoint);
    }

    [Fact]
    public void AssetPriceChartService_PrePurchaseForeignLookbackBar_UsesTransactionFxInsteadOfOneToOne()
    {
        var today = new DateOnly(2026, 6, 15);
        var service = new AssetPriceChartService(_bondCalculator);

        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 6, 1),
                Type = InvestmentTxType.Buy,
                Ticker = "AAPL",
                AssetClass = AssetClass.Stock,
                Quantity = 2m,
                UnitPrice = 200m,
                Currency = "USD",
                ExchangeRateToPln = 4.00m
            }
        };

        var history = new[]
        {
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 5, 25), ClosePrice = 195m, Currency = "USD" },
            new MarketPriceHistoryEntry { Ticker = "AAPL", PriceDate = new DateOnly(2026, 6, 1), ClosePrice = 200m, Currency = "USD" }
        };

        // Empty currentFxRates simulates offline state; May 25 lookback bar must still convert at 4.00 PLN/USD (= 780 PLN).
        var snap = service.BuildSnapshot(
            txs,
            history,
            new Dictionary<string, MarketPriceEntry>(),
            new Dictionary<string, decimal>(),
            null,
            AssetPriceFilterMode.AllStocks,
            null,
            null,
            today);

        var aapl = Assert.Single(snap.VisibleSeries);
        var lookbackPoint = Assert.Single(aapl.Points, p => p.Date == new DateOnly(2026, 5, 25));
        Assert.Equal(780m, lookbackPoint.PricePln);
    }

    [Fact]
    public async Task InvestmentsViewModel_RangeAndBuyBannerMutuallyExclusiveAndDeleteClearsBuyBanner()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await repo.InitializeAsync();

        var buyTx = await repo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 1, 10),
            Type = InvestmentTxType.Buy,
            Ticker = "XTB.WA",
            AssetClass = AssetClass.Stock,
            Quantity = 10m,
            UnitPrice = 60m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        await repo.UpsertMarketPriceHistoryAsync(new[]
        {
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 1, 10), ClosePrice = 60m, Currency = "PLN" },
            new MarketPriceHistoryEntry { Ticker = "XTB.WA", PriceDate = new DateOnly(2026, 6, 10), ClosePrice = 75m, Currency = "PLN" }
        });

        var today = new DateOnly(2026, 12, 30);
        var vm = new InvestmentsViewModel(
            repo,
            new PortfolioCalculator(_bondCalculator, () => today),
            new CapturingDialogService(),
            bondCalculator: _bondCalculator,
            priceChartService: new AssetPriceChartService(_bondCalculator),
            todayProvider: () => today);

        await vm.LoadAsync();

        var marker = vm.AssetPriceSeries
            .OfType<ScatterSeries<BuyMarkerChartPoint, PlusBadgeGeometry>>()
            .Single()
            .Values!
            .First();

        vm.InspectChartPointsCommand.Execute(marker);
        Assert.True(vm.HasSelectedBuyMarker);

        vm.MeasureRangeCommand.Execute(new PriceChartRangeRequest(0, 1));
        Assert.True(vm.HasRangeMeasurement);
        Assert.False(vm.HasSelectedBuyMarker);

        vm.InspectChartPointsCommand.Execute(marker);
        Assert.True(vm.HasSelectedBuyMarker);
        Assert.False(vm.HasRangeMeasurement);

        await vm.DeleteTransactionCommand.ExecuteAsync(vm.LedgerTransactions.Single(t => t.Id == buyTx.Id));
        Assert.False(vm.HasSelectedBuyMarker);
    }
}

