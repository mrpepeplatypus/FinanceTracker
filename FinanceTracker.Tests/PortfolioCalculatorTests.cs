using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class PortfolioCalculatorTests
{
    private readonly PortfolioCalculator _calculator = new();

    [Fact]
    public void Calculate_EmptyTransactions_ReturnsZeroedSummaryAndNoHoldings()
    {
        var snapshot = _calculator.Calculate(
            Array.Empty<InvestmentTransaction>(),
            new Dictionary<string, decimal>());

        Assert.Empty(snapshot.Holdings);
        Assert.Equal(0m, snapshot.Summary.TotalPortfolioValuePln);
        Assert.Equal(0m, snapshot.Summary.CostBasisPln);
        Assert.Equal(0m, snapshot.Summary.TotalProfitLossPln);
        Assert.Equal(0m, snapshot.Summary.TotalProfitLossPercent);
        Assert.Equal(0m, snapshot.Summary.AvailableCashPln);
        Assert.True(snapshot.Summary.IsProfit);
    }

    [Fact]
    public void Calculate_SingleBuyWithFee_CapitalizesFeeIntoCostBasisAndAverageBuyPrice()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 10),
                Type = InvestmentTxType.Deposit,
                UnitPrice = 1000m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 11),
                Type = InvestmentTxType.Buy,
                Ticker = "XTB.WA",
                AssetClass = AssetClass.Stock,
                Quantity = 10m,
                UnitPrice = 50m,
                Fee = 5m
            }
        };

        var prices = new Dictionary<string, decimal> { ["XTB.WA"] = 60m };
        var snapshot = _calculator.Calculate(txs, prices);

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal("XTB.WA", holding.Ticker);
        Assert.Equal(10m, holding.Quantity);
        Assert.Equal(50.50m, holding.AverageBuyPricePln);
        Assert.Equal(60m, holding.CurrentPricePln);
        Assert.Equal(600m, holding.MarketValuePln);
        Assert.Equal(95m, holding.ProfitLossPln);
        Assert.Equal(95m / 505m, holding.ProfitLossPercent);
        Assert.Equal(1m, holding.PortfolioWeightPercent);
        Assert.True(holding.IsProfit);

        Assert.Equal(495m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(1095m, snapshot.Summary.TotalPortfolioValuePln);
        Assert.Equal(505m, snapshot.Summary.CostBasisPln);
        Assert.Equal(95m, snapshot.Summary.UnrealizedProfitLossPln);
        Assert.Equal(0m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(95m, snapshot.Summary.TotalProfitLossPln);
    }

    [Fact]
    public void Calculate_PartialSell_PreservesAverageCostAndRealizesNetProfit()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 2, 1),
                Type = InvestmentTxType.Deposit,
                UnitPrice = 2000m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 2, 2),
                Type = InvestmentTxType.Buy,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 10m,
                UnitPrice = 50m,
                Fee = 5m
            },
            new InvestmentTransaction
            {
                Id = 3,
                Date = new DateOnly(2026, 3, 1),
                Type = InvestmentTxType.Sell,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 4m,
                UnitPrice = 70m,
                Fee = 4m,
                Tax = 0m
            }
        };

        var prices = new Dictionary<string, decimal> { ["SPYL.DE"] = 65m };
        var snapshot = _calculator.Calculate(txs, prices);

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal(6m, holding.Quantity);
        Assert.Equal(50.50m, holding.AverageBuyPricePln);
        Assert.Equal(390m, holding.MarketValuePln);
        Assert.Equal(87m, holding.ProfitLossPln);

        // Net proceeds: (4 * 70 - 4) = 276; cost removed: 4 * 50.50 = 202 => realized +74.
        Assert.Equal(74m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(87m, snapshot.Summary.UnrealizedProfitLossPln);
        Assert.Equal(161m, snapshot.Summary.TotalProfitLossPln);
        Assert.Equal(1771m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(2161m, snapshot.Summary.TotalPortfolioValuePln);
        Assert.Equal(
            snapshot.Summary.TotalPortfolioValuePln - snapshot.Summary.NetDepositedCapitalPln,
            snapshot.Summary.TotalProfitLossPln);
    }

    [Fact]
    public void Calculate_FullSellAndRebuy_ExcludesClosedPositionAndResetsCostBasis()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 1),
                Type = InvestmentTxType.Buy,
                Ticker = "BTC",
                AssetClass = AssetClass.Crypto,
                Quantity = 0.3m,
                UnitPrice = 100000m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 15),
                Type = InvestmentTxType.Sell,
                Ticker = "BTC",
                AssetClass = AssetClass.Crypto,
                Quantity = 0.3m,
                UnitPrice = 120000m
            }
        };

        var closedSnapshot = _calculator.Calculate(txs, new Dictionary<string, decimal> { ["BTC"] = 125000m });
        Assert.Empty(closedSnapshot.Holdings);
        Assert.Equal(0m, closedSnapshot.Summary.CostBasisPln);
        Assert.Equal(6000m, closedSnapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(6000m / 30000m, closedSnapshot.Summary.TotalProfitLossPercent);

        var rebuyTxs = txs.Append(new InvestmentTransaction
        {
            Id = 3,
            Date = new DateOnly(2026, 2, 1),
            Type = InvestmentTxType.Buy,
            Ticker = "BTC",
            AssetClass = AssetClass.Crypto,
            Quantity = 0.1m,
            UnitPrice = 150000m
        }).ToArray();

        var rebuySnapshot = _calculator.Calculate(rebuyTxs, new Dictionary<string, decimal> { ["BTC"] = 160000m });
        var holding = Assert.Single(rebuySnapshot.Holdings);
        Assert.Equal(0.1m, holding.Quantity);
        Assert.Equal(150000m, holding.AverageBuyPricePln);
        Assert.Equal(1000m, holding.ProfitLossPln);
        Assert.Equal(6000m, rebuySnapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(7000m, rebuySnapshot.Summary.TotalProfitLossPln);
    }

    [Fact]
    public void Calculate_ForeignCurrencyHolding_CapturesBothAssetAndFxGain()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 5),
                Type = InvestmentTxType.Buy,
                Ticker = "SPYL.DE",
                AssetClass = AssetClass.Etf,
                Quantity = 10m,
                UnitPrice = 12m,
                Currency = "EUR",
                ExchangeRateToPln = 4.20m
            }
        };

        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["SPYL.DE"] = new MarketPriceEntry { Ticker = "SPYL.DE", Price = 12m, Currency = "EUR" }
        };
        var fxRates = new Dictionary<string, decimal> { ["EUR"] = 4.50m };

        var snapshot = _calculator.Calculate(txs, prices, fxRates);

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal(50.40m, holding.AverageBuyPricePln);
        Assert.Equal(54.00m, holding.CurrentPricePln);
        Assert.Equal(540.00m, holding.MarketValuePln);
        Assert.Equal(36.00m, holding.ProfitLossPln);
        Assert.Equal("EUR", holding.Currency);
    }

    [Fact]
    public void Calculate_DividendsAndInterestWithBelkaTax_CreditAvailableCashAndRealizedPl()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 1),
                Type = InvestmentTxType.Deposit,
                UnitPrice = 5000m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 2),
                Type = InvestmentTxType.Buy,
                Ticker = "ORLEN.WA",
                AssetClass = AssetClass.Stock,
                Quantity = 50m,
                UnitPrice = 60m
            },
            new InvestmentTransaction
            {
                Id = 3,
                Date = new DateOnly(2026, 6, 15),
                Type = InvestmentTxType.Dividend,
                Ticker = "ORLEN.WA",
                AssetClass = AssetClass.Stock,
                Quantity = 1m,
                UnitPrice = 200m,
                Tax = 38m
            },
            new InvestmentTransaction
            {
                Id = 4,
                Date = new DateOnly(2026, 7, 1),
                Type = InvestmentTxType.Interest,
                Ticker = "EDO",
                AssetClass = AssetClass.Bond,
                Quantity = 1m,
                UnitPrice = 100m,
                Tax = 19m
            }
        };

        var prices = new Dictionary<string, decimal> { ["ORLEN.WA"] = 60m };
        var snapshot = _calculator.Calculate(txs, prices);

        Assert.Equal(243m, snapshot.Summary.TotalDividendsAndInterestPln);
        Assert.Equal(243m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(2243m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(5243m, snapshot.Summary.TotalPortfolioValuePln);
        Assert.Equal(243m, snapshot.Summary.TotalProfitLossPln);
    }

    [Fact]
    public void Calculate_MissingMarketPrice_FallsBackToLastTradePrice()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 3, 1),
                Type = InvestmentTxType.Buy,
                Ticker = "COI0330",
                AssetClass = AssetClass.Bond,
                Quantity = 25m,
                UnitPrice = 100m
            }
        };

        var snapshot = _calculator.Calculate(txs, new Dictionary<string, decimal>());

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal(100m, holding.CurrentPricePln);
        Assert.Equal(2500m, holding.MarketValuePln);
        Assert.Equal(0m, holding.ProfitLossPln);
    }

    [Fact]
    public void Calculate_MultipleHoldings_ComputesWeightsAndOrdersByMarketValueDescending()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 1),
                Type = InvestmentTxType.Buy,
                Ticker = "SMALL",
                AssetClass = AssetClass.Stock,
                Quantity = 10m,
                UnitPrice = 100m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 2),
                Type = InvestmentTxType.Buy,
                Ticker = "LARGE",
                AssetClass = AssetClass.Etf,
                Quantity = 30m,
                UnitPrice = 100m
            }
        };

        var prices = new Dictionary<string, decimal>
        {
            ["SMALL"] = 100m,
            ["LARGE"] = 100m
        };

        var snapshot = _calculator.Calculate(txs, prices);

        Assert.Equal(2, snapshot.Holdings.Count);
        Assert.Equal("LARGE", snapshot.Holdings[0].Ticker);
        Assert.Equal(0.75m, snapshot.Holdings[0].PortfolioWeightPercent);
        Assert.Equal("SMALL", snapshot.Holdings[1].Ticker);
        Assert.Equal(0.25m, snapshot.Holdings[1].PortfolioWeightPercent);
    }

    [Fact]
    public void Calculate_SameDaySellEnteredBeforeBackdatedBuy_OrdersBuyBeforeSell()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 5, 10),
                Type = InvestmentTxType.Sell,
                Ticker = "XTB.WA",
                AssetClass = AssetClass.Stock,
                Quantity = 5m,
                UnitPrice = 80m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 5, 10),
                Type = InvestmentTxType.Buy,
                Ticker = "XTB.WA",
                AssetClass = AssetClass.Stock,
                Quantity = 10m,
                UnitPrice = 60m
            }
        };

        var snapshot = _calculator.Calculate(txs, new Dictionary<string, decimal> { ["XTB.WA"] = 80m });

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal(5m, holding.Quantity);
        Assert.Equal(60m, holding.AverageBuyPricePln);
        Assert.Equal(100m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(100m, snapshot.Summary.UnrealizedProfitLossPln);
    }

    [Fact]
    public void Calculate_Oversell_ClampsToHeldQuantityWithoutPhantomProceeds()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 1),
                Type = InvestmentTxType.Buy,
                Ticker = "AAPL",
                AssetClass = AssetClass.Stock,
                Quantity = 10m,
                UnitPrice = 100m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 2),
                Type = InvestmentTxType.Sell,
                Ticker = "AAPL",
                AssetClass = AssetClass.Stock,
                Quantity = 15m,
                UnitPrice = 120m,
                Fee = 15m
            }
        };

        var snapshot = _calculator.Calculate(txs, new Dictionary<string, decimal>());

        Assert.Empty(snapshot.Holdings);
        // Only 10 of 15 units existed: gross 1200 minus proportional fee 10 minus cost 1000 = +190.
        Assert.Equal(190m, snapshot.Summary.RealizedProfitLossPln);
        Assert.Equal(190m, snapshot.Summary.AvailableCashPln);
    }

    [Fact]
    public void Calculate_ForeignCurrencyOverrideWithoutMatchingFx_DoesNotBleedOtherCurrencyRate()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 5),
                Type = InvestmentTxType.Buy,
                Ticker = "VOO",
                AssetClass = AssetClass.Etf,
                Quantity = 2m,
                UnitPrice = 100m,
                Currency = "USD",
                ExchangeRateToPln = 4.00m
            }
        };

        var prices = new Dictionary<string, MarketPriceEntry>
        {
            ["VOO"] = new MarketPriceEntry { Ticker = "VOO", Price = 100m, Currency = "EUR" }
        };

        // No EUR FX rate exists, so calculator must fall back to last USD trade rather than applying USD FX to EUR.
        var snapshot = _calculator.Calculate(txs, prices, new Dictionary<string, decimal>());

        var holding = Assert.Single(snapshot.Holdings);
        Assert.Equal(400m, holding.CurrentPricePln);
        Assert.Equal(0m, holding.ProfitLossPln);
    }

    [Fact]
    public void Calculate_DepositAndWithdrawalFees_ReduceCashAndRealizedPl()
    {
        var txs = new[]
        {
            new InvestmentTransaction
            {
                Id = 1,
                Date = new DateOnly(2026, 1, 1),
                Type = InvestmentTxType.Deposit,
                UnitPrice = 1000m,
                Fee = 10m
            },
            new InvestmentTransaction
            {
                Id = 2,
                Date = new DateOnly(2026, 1, 2),
                Type = InvestmentTxType.Withdrawal,
                UnitPrice = 400m,
                Fee = 5m
            }
        };

        var snapshot = _calculator.Calculate(txs, new Dictionary<string, decimal>());

        Assert.Equal(600m, snapshot.Summary.NetDepositedCapitalPln);
        Assert.Equal(585m, snapshot.Summary.AvailableCashPln);
        Assert.Equal(-15m, snapshot.Summary.RealizedProfitLossPln);
    }

    [Fact]
    public void CalculateHistoricalValuesPln_MatchesIndividualSliceCalculationsExactDecimal()
    {
        var txs = new[]
        {
            new InvestmentTransaction { Id = 1, Date = new DateOnly(2025, 1, 10), Type = InvestmentTxType.Deposit, UnitPrice = 15000m, Fee = 5m },
            new InvestmentTransaction { Id = 2, Date = new DateOnly(2025, 1, 12), Type = InvestmentTxType.Buy, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 50m, UnitPrice = 12.5m, Currency = "EUR", ExchangeRateToPln = 4.25m, Fee = 2m },
            new InvestmentTransaction { Id = 3, Date = new DateOnly(2025, 3, 5), Type = InvestmentTxType.Dividend, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 1m, UnitPrice = 40m, Tax = 7.6m, Currency = "EUR", ExchangeRateToPln = 4.30m },
            new InvestmentTransaction { Id = 4, Date = new DateOnly(2025, 6, 20), Type = InvestmentTxType.Sell, Ticker = "SPYL.DE", AssetClass = AssetClass.Etf, Quantity = 20m, UnitPrice = 14m, Currency = "EUR", ExchangeRateToPln = 4.35m, Fee = 1.5m, Tax = 12m },
            new InvestmentTransaction { Id = 5, Date = new DateOnly(2025, 9, 1), Type = InvestmentTxType.Withdrawal, UnitPrice = 2000m, Fee = 3m }
        };

        var checkpoints = new[]
        {
            new DateOnly(2025, 1, 1),
            new DateOnly(2025, 1, 31),
            new DateOnly(2025, 3, 31),
            new DateOnly(2025, 6, 30),
            new DateOnly(2025, 12, 31)
        };

        var batchValues = _calculator.CalculateHistoricalValuesPln(txs, checkpoints);
        var emptyPrices = new Dictionary<string, MarketPriceEntry>();
        var emptyFx = new Dictionary<string, decimal>();

        Assert.Equal(checkpoints.Length, batchValues.Count);
        for (int i = 0; i < checkpoints.Length; i++)
        {
            var slice = txs.Where(t => t.Date <= checkpoints[i]).ToList();
            decimal expected = slice.Count > 0
                ? _calculator.Calculate(slice, emptyPrices, emptyFx).Summary.TotalPortfolioValuePln
                : 0m;
            Assert.Equal(expected, batchValues[i]);
        }
    }
}

