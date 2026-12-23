using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Localization;
using FinanceTracker.ViewModel;
using LiveChartsCore.SkiaSharpView;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class OverviewTests
{
    private readonly PortfolioCalculator _calculator = new();
    private readonly OverviewAnalyticsService _analytics;

    public OverviewTests()
    {
        _analytics = new OverviewAnalyticsService(_calculator);
    }

    [Fact]
    public void ResolvePeriodBounds_ComputesExactInclusiveCalendarRangesIncludingYearRollover()
    {
        var today = new DateOnly(2026, 2, 18);

        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
            OverviewAnalyticsService.ResolvePeriodBounds(OverviewPeriod.Month, today));

        // 6 months inclusive ending Feb 2026: Sep, Oct, Nov, Dec 2025 + Jan, Feb 2026.
        Assert.Equal((new DateOnly(2025, 9, 1), new DateOnly(2026, 2, 28)),
            OverviewAnalyticsService.ResolvePeriodBounds(OverviewPeriod.SixMonths, today));

        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28)),
            OverviewAnalyticsService.ResolvePeriodBounds(OverviewPeriod.YearToDate, today));

        // 12 months inclusive ending Feb 2026: Mar 2025 through Feb 2026.
        Assert.Equal((new DateOnly(2025, 3, 1), new DateOnly(2026, 2, 28)),
            OverviewAnalyticsService.ResolvePeriodBounds(OverviewPeriod.OneYear, today));

        Assert.Equal(((DateOnly?)null, (DateOnly?)null),
            OverviewAnalyticsService.ResolvePeriodBounds(OverviewPeriod.AllTime, today));
    }

    [Fact]
    public void BuildSnapshot_FiltersCashFlowByAllFivePeriodsAndExcludesFutureMonthsFromBoundedPeriods()
    {
        var today = new DateOnly(2026, 8, 15);
        var items = new[]
        {
            new CashFlowItem { Year = 2025, Month = 1, Kind = CashFlowKind.Income, Name = "Job", Value = 1000m },
            new CashFlowItem { Year = 2025, Month = 9, Kind = CashFlowKind.Income, Name = "Job", Value = 2000m },
            new CashFlowItem { Year = 2026, Month = 1, Kind = CashFlowKind.Income, Name = "Job", Value = 3000m },
            new CashFlowItem { Year = 2026, Month = 3, Kind = CashFlowKind.Income, Name = "Job", Value = 4000m },
            new CashFlowItem { Year = 2026, Month = 8, Kind = CashFlowKind.Income, Name = "Job", Value = 5000m },
            new CashFlowItem { Year = 2026, Month = 8, Kind = CashFlowKind.Spending, Name = "Rent", Value = 2000m },
            new CashFlowItem { Year = 2026, Month = 9, Kind = CashFlowKind.Income, Name = "Planned", Value = 9000m }
        };

        var emptyTx = Array.Empty<InvestmentTransaction>();
        var emptyPrices = new Dictionary<string, MarketPriceEntry>();
        var emptyFx = new Dictionary<string, decimal>();

        var month = _analytics.BuildSnapshot(items, emptyTx, emptyPrices, emptyFx, OverviewPeriod.Month, 2026, today);
        Assert.Equal(5000m, month.TotalIncomePln);
        Assert.Equal(2000m, month.TotalSpendingPln);
        Assert.Equal(3000m, month.NetBalancePln);
        Assert.Equal(0.6m, month.SavingsRatePercent);
        Assert.True(month.HasIncomeForSavingsRate);
        Assert.True(month.IsBalancePositive);

        var sixMonths = _analytics.BuildSnapshot(items, emptyTx, emptyPrices, emptyFx, OverviewPeriod.SixMonths, 2026, today);
        Assert.Equal(9000m, sixMonths.TotalIncomePln); // Mar + Aug

        var ytd = _analytics.BuildSnapshot(items, emptyTx, emptyPrices, emptyFx, OverviewPeriod.YearToDate, 2026, today);
        Assert.Equal(12000m, ytd.TotalIncomePln); // Jan + Mar + Aug

        var oneYear = _analytics.BuildSnapshot(items, emptyTx, emptyPrices, emptyFx, OverviewPeriod.OneYear, 2026, today);
        Assert.Equal(14000m, oneYear.TotalIncomePln); // Sep 2025 + Jan + Mar + Aug

        var allTime = _analytics.BuildSnapshot(items, emptyTx, emptyPrices, emptyFx, OverviewPeriod.AllTime, 2026, today);
        Assert.Equal(24000m, allTime.TotalIncomePln); // Includes 2025-01 and planned 2026-09
    }

    [Fact]
    public void BuildSnapshot_BuildsYearlyTwelveMonthBarsAndRankingsCorrectly()
    {
        var today = new DateOnly(2026, 6, 10);
        var items = new[]
        {
            new CashFlowItem { Year = 2026, Month = 1, Kind = CashFlowKind.Income, Name = "Job", Value = 8000m, ColorHex = "#2ECC71" },
            new CashFlowItem { Year = 2026, Month = 2, Kind = CashFlowKind.Income, Name = "job ", Value = 8500m, ColorHex = "#4CAF50" },
            new CashFlowItem { Year = 2026, Month = 2, Kind = CashFlowKind.Income, Name = "Freelance", Value = 3500m, ColorHex = "#3498DB" },
            new CashFlowItem { Year = 2026, Month = 1, Kind = CashFlowKind.Spending, Name = "Rent", Value = 3000m, ColorHex = "#E74C3C" },
            new CashFlowItem { Year = 2026, Month = 2, Kind = CashFlowKind.Spending, Name = "Rent", Value = 3000m, ColorHex = "#E74C3C" },
            new CashFlowItem { Year = 2026, Month = 2, Kind = CashFlowKind.Spending, Name = "Groceries", Value = 2000m, ColorHex = "#F1C40F" },
            new CashFlowItem { Year = 2026, Month = 2, Kind = CashFlowKind.Spending, Name = "ZeroItem", Value = 0m, ColorHex = "#999999" },
            new CashFlowItem { Year = 2025, Month = 12, Kind = CashFlowKind.Spending, Name = "Holiday", Value = 5000m }
        };

        var snap = _analytics.BuildSnapshot(
            items,
            Array.Empty<InvestmentTransaction>(),
            new Dictionary<string, MarketPriceEntry>(),
            new Dictionary<string, decimal>(),
            OverviewPeriod.YearToDate,
            2026,
            today);

        Assert.Equal(12, snap.YearlyMonthlyBars.Count);
        Assert.True(snap.HasMonthlyChartData);
        Assert.Equal(8000m, snap.YearlyMonthlyBars[0].IncomePln);
        Assert.Equal(3000m, snap.YearlyMonthlyBars[0].SpendingPln);
        Assert.Equal(12000m, snap.YearlyMonthlyBars[1].IncomePln);
        Assert.Equal(5000m, snap.YearlyMonthlyBars[1].SpendingPln);
        Assert.Equal(0m, snap.YearlyMonthlyBars[5].IncomePln);
        Assert.Equal(20000m, snap.ChartYearTotalIncomePln);
        Assert.Equal(8000m, snap.ChartYearTotalSpendingPln);
        Assert.Equal(12000m, snap.ChartYearNetBalancePln);

        // Rankings aggregate case-insensitively across months and skip zero-value rows.
        Assert.Equal(2, snap.TopIncomes.Count);
        Assert.Equal(1, snap.TopIncomes[0].Rank);
        Assert.Equal("job", snap.TopIncomes[0].Name);
        Assert.Equal(16500m, snap.TopIncomes[0].TotalPln);
        Assert.Equal(16500m / 20000m, snap.TopIncomes[0].SharePercent);
        Assert.Equal(1.0, snap.TopIncomes[0].RelativeBarRatio, precision: 6);
        Assert.Equal("#4CAF50", snap.TopIncomes[0].ColorHex);

        Assert.Equal(2, snap.TopSpendings.Count);
        Assert.Equal("Rent", snap.TopSpendings[0].Name);
        Assert.Equal(6000m, snap.TopSpendings[0].TotalPln);
        Assert.Equal(0.75m, snap.TopSpendings[0].SharePercent);
        Assert.Equal("Groceries", snap.TopSpendings[1].Name);
        Assert.Equal(2000m, snap.TopSpendings[1].TotalPln);
        Assert.Equal(0.25m, snap.TopSpendings[1].SharePercent);
        Assert.Equal(1m, snap.TopSpendings.Sum(x => x.SharePercent));
    }

    [Fact]
    public void BuildSnapshot_ZeroIncomeWithSpendings_DoesNotDivideByZero()
    {
        var today = new DateOnly(2026, 4, 10);
        var items = new[]
        {
            new CashFlowItem { Year = 2026, Month = 4, Kind = CashFlowKind.Spending, Name = "Rent", Value = 1500m }
        };

        var snap = _analytics.BuildSnapshot(
            items,
            Array.Empty<InvestmentTransaction>(),
            new Dictionary<string, MarketPriceEntry>(),
            new Dictionary<string, decimal>(),
            OverviewPeriod.Month,
            2026,
            today);

        Assert.False(snap.HasIncomeForSavingsRate);
        Assert.Equal(0m, snap.SavingsRatePercent);
        Assert.Equal(-1500m, snap.NetBalancePln);
        Assert.False(snap.IsBalancePositive);
    }

    [Fact]
    public void BuildSnapshot_InvestmentWalletGrowth_SatisfiesAccountingIdentityAcrossPeriodsAndNegativeCash()
    {
        var today = new DateOnly(2026, 12, 23);
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 5), Type = InvestmentTxType.Deposit, UnitPrice = 10000m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 1, 6), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 100m, UnitPrice = 100m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2026, 11, 10), Type = InvestmentTxType.Deposit, UnitPrice = 2000m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2026, 11, 11), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 20m, UnitPrice = 100m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 5, Date = new DateOnly(2026, 12, 5), Type = InvestmentTxType.Deposit, UnitPrice = 1000m },
            new InvestmentTransaction { Id = 6, Date = new DateOnly(2026, 12, 6), Type = InvestmentTxType.Dividend, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 1m, UnitPrice = 300m, Currency = "PLN", ExchangeRateToPln = 1m },
            new InvestmentTransaction { Id = 7, Date = new DateOnly(2026, 12, 7), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 10m, UnitPrice = 110m, Currency = "PLN", ExchangeRateToPln = 1m }
        };

        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["SPYL.DE"] = new MarketPriceEntry { Ticker = "SPYL.DE", Price = 115m, Currency = "PLN" }
        };
        var fx = new Dictionary<string, decimal> { ["PLN"] = 1m };

        var portfolioDirect = _calculator.Calculate(txs, prices, fx).Summary;

        foreach (OverviewPeriod period in Enum.GetValues<OverviewPeriod>())
        {
            var snap = _analytics.BuildSnapshot(Array.Empty<CashFlowItem>(), txs, prices, fx, period, 2026, today);
            var inv = snap.Investments;

            Assert.True(inv.HasInvestments);
            Assert.Equal(portfolioDirect.TotalPortfolioValuePln, inv.CurrentPortfolioValuePln);
            Assert.Equal(portfolioDirect.TotalProfitLossPln, inv.TotalProfitLossPln);

            // Fundamental wallet growth decomposition must always hold exactly.
            Assert.Equal(
                inv.EndValuePln,
                inv.StartValuePln + inv.PeriodNetContributionsPln + inv.PeriodProfitLossPln,
                precision: 10);
            Assert.Equal(inv.EndValuePln - inv.StartValuePln, inv.WalletGrowthPln, precision: 10);
            Assert.True(inv.HistoryPoints.Count >= 2);
        }

        var monthSnap = _analytics.BuildSnapshot(Array.Empty<CashFlowItem>(), txs, prices, fx, OverviewPeriod.Month, 2026, today).Investments;
        Assert.Equal(12000m, monthSnap.StartValuePln);
        Assert.Equal(15150m, monthSnap.EndValuePln);
        Assert.Equal(3150m, monthSnap.WalletGrowthPln);
        Assert.True(monthSnap.HasWalletGrowthPercent);
        Assert.Equal(3150m / 12000m, monthSnap.WalletGrowthPercent);
        Assert.Equal(1000m, monthSnap.PeriodNetContributionsPln);
        Assert.Equal(2150m, monthSnap.PeriodProfitLossPln);
        Assert.Equal(300m, monthSnap.PeriodDividendsAndInterestPln);
        Assert.Equal(3, monthSnap.PeriodTransactionCount);

        var allTimeSnap = _analytics.BuildSnapshot(Array.Empty<CashFlowItem>(), txs, prices, fx, OverviewPeriod.AllTime, 2026, today).Investments;
        Assert.Equal(portfolioDirect.TotalProfitLossPercent, allTimeSnap.PeriodReturnPercent);
        Assert.False(allTimeSnap.HasWalletGrowthPercent);
        Assert.Equal(0m, allTimeSnap.WalletGrowthPercent);
    }

    [Fact]
    public void BuildSnapshot_UnDepositedBuys_CapturesEffectiveContributionsWithoutBreakingIdentity()
    {
        var today = new DateOnly(2026, 12, 20);
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 3, 1), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 100m, UnitPrice = 100m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2026, 12, 5), Type = InvestmentTxType.Buy, Ticker = "XTB.WA", AssetClass = AssetClass.Stock, Quantity = 10m, UnitPrice = 110m }
        };
        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["XTB.WA"] = new MarketPriceEntry { Ticker = "XTB.WA", Price = 120m, Currency = "PLN" }
        };

        var inv = _analytics.BuildSnapshot(
            Array.Empty<CashFlowItem>(),
            txs,
            prices,
            new Dictionary<string, decimal>(),
            OverviewPeriod.Month,
            2026,
            today).Investments;

        Assert.Equal(10000m, inv.StartValuePln);
        Assert.Equal(13200m, inv.EndValuePln);
        Assert.Equal(1100m, inv.PeriodNetContributionsPln);
        Assert.Equal(2100m, inv.PeriodProfitLossPln);
        Assert.Equal(3200m, inv.WalletGrowthPln);
        Assert.Equal(inv.EndValuePln, inv.StartValuePln + inv.PeriodNetContributionsPln + inv.PeriodProfitLossPln);
    }

    [Fact]
    public void BuildSnapshot_YearToDateInJanuary_ProducesAtLeastTwoWalletHistoryPoints()
    {
        var today = new DateOnly(2026, 1, 15);
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2026, 1, 5), Type = InvestmentTxType.Deposit, UnitPrice = 5000m }
        };

        var inv = _analytics.BuildSnapshot(
            Array.Empty<CashFlowItem>(),
            txs,
            new Dictionary<string, MarketPriceEntry>(),
            new Dictionary<string, decimal>(),
            OverviewPeriod.YearToDate,
            2026,
            today).Investments;

        Assert.True(inv.HistoryPoints.Count >= 2);
        Assert.Equal(0m, inv.HistoryPoints[0].ValuePln);
        Assert.Equal(5000m, inv.HistoryPoints[^1].ValuePln);
    }

    [Fact]
    public async Task DashboardViewModel_LoadsFromSqliteSwitchesPeriodsYearsAndLanguages()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var investmentRepo = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await cashFlowRepo.InitializeAsync();
        await investmentRepo.InitializeAsync();

        await cashFlowRepo.SaveMonthAsync(CashFlowKind.Income, 2026, 12, new[]
        {
            new CashFlowItem { Name = "Job", Value = 10000m, ColorHex = "#2ECC71" }
        });
        await cashFlowRepo.SaveMonthAsync(CashFlowKind.Spending, 2026, 12, new[]
        {
            new CashFlowItem { Name = "Rent", Value = 3500m, ColorHex = "#E74C3C" },
            new CashFlowItem { Name = "Food", Value = 1500m, ColorHex = "#F1C40F" }
        });
        await cashFlowRepo.SaveMonthAsync(CashFlowKind.Income, 2025, 6, new[]
        {
            new CashFlowItem { Name = "Bonus", Value = 4000m, ColorHex = "#3498DB" }
        });

        await investmentRepo.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 12, 2),
            Type = InvestmentTxType.Deposit,
            AssetClass = AssetClass.Cash,
            Quantity = 1m,
            UnitPrice = 5000m,
            Currency = "PLN",
            ExchangeRateToPln = 1m
        });

        var localization = new LocalizationService();
        var vm = new DashboardViewModel(
            cashFlowRepo,
            investmentRepo,
            _analytics,
            localization,
            todayProvider: () => new DateOnly(2026, 12, 23));

        await vm.LoadAsync();

        Assert.Equal(OverviewPeriod.Month, vm.SelectedPeriod);
        Assert.Equal(10000m, vm.TotalIncomePln);
        Assert.Equal(5000m, vm.TotalSpendingPln);
        Assert.Equal(5000m, vm.NetBalancePln);
        Assert.True(vm.IsBalancePositive);
        Assert.Equal(2, vm.TopSpendings.Count);
        Assert.Equal("Rent", vm.TopSpendings[0].Name);
        Assert.Single(vm.TopIncomes);
        Assert.Equal(5000m, vm.CurrentPortfolioValuePln);
        Assert.True(vm.HasMonthlyChartData);
        Assert.Equal(2, vm.MonthlyCashFlowSeries.Length);
        Assert.All(vm.MonthlyCashFlowSeries, s => Assert.True(Assert.IsType<ColumnSeries<double>>(s).IgnoresBarPosition));

        vm.SelectPeriodCommand.Execute(OverviewPeriod.AllTime);
        Assert.True(vm.IsAllTimePeriodSelected);
        Assert.Equal(14000m, vm.TotalIncomePln);
        Assert.Equal("All recorded history", vm.PeriodRangeDisplay);

        vm.PreviousChartYearCommand.Execute(null);
        Assert.Equal(2025, vm.SelectedChartYear);
        Assert.Equal(4000m, vm.ChartYearTotalIncomePln);
        Assert.Equal(0m, vm.ChartYearTotalSpendingPln);

        localization.SetLanguage(AppLanguage.Polish);
        Assert.Equal("Cała zapisana historia", vm.PeriodRangeDisplay);
        Assert.Equal("Przychody", vm.MonthlyCashFlowSeries[0].Name);
        Assert.Equal("Wydatki", vm.MonthlyCashFlowSeries[1].Name);
    }
}
