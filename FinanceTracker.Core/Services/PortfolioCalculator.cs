using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class PortfolioCalculator : IPortfolioCalculator
{
    private const string BaseCurrency = "PLN";

    private sealed class PositionState
    {
        public required string Ticker { get; init; }
        public AssetClass AssetClass { get; set; }
        public string Currency { get; set; } = BaseCurrency;
        public decimal Quantity { get; set; }
        public decimal CostBasisPln { get; set; }
        public decimal LastTradePrice { get; set; }
        public string LastTradeCurrency { get; set; } = BaseCurrency;
        public decimal LastTradeFxRate { get; set; } = 1m;
    }

    private sealed class LedgerReplayState
    {
        public Dictionary<string, decimal> TxFxFallback { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };

        public Dictionary<string, PositionState> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public decimal AvailableCashPln { get; set; }
        public decimal RealizedProfitLossPln { get; set; }
        public decimal NetDepositedCapitalPln { get; set; }
        public decimal ClosedCostBasisPln { get; set; }
        public decimal PeakExternalCapitalPln { get; set; }
        public decimal TotalDividendsAndInterestPln { get; set; }
    }

    public PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, decimal> currentPricesPln,
        IReadOnlyDictionary<string, decimal>? currentFxRates = null)
    {
        var priceEntries = new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in currentPricesPln)
        {
            string normalizedTicker = NormalizeTicker(pair.Key);
            if (!string.IsNullOrEmpty(normalizedTicker))
            {
                priceEntries[normalizedTicker] = new MarketPriceEntry
                {
                    Ticker = normalizedTicker,
                    Price = pair.Value,
                    Currency = BaseCurrency,
                    IsManualOverride = true
                };
            }
        }

        return Calculate(
            transactions,
            priceEntries,
            currentFxRates ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase));
    }

    public PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates)
    {
        var priceLookup = new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in currentPrices)
        {
            string key = NormalizeTicker(pair.Key);
            if (!string.IsNullOrEmpty(key))
            {
                priceLookup[key] = pair.Value;
            }
        }

        var fxLookup = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };
        foreach (var pair in currentFxRates)
        {
            string key = NormalizeCurrency(pair.Key);
            if (pair.Value > 0m)
            {
                fxLookup[key] = pair.Value;
            }
        }

        var state = new LedgerReplayState();

        // Order same-day entries logically so a backdated buy still precedes a same-day sell.
        var ordered = OrderChronologically(transactions);
        foreach (var tx in ordered)
        {
            ApplyTransaction(state, tx);
        }

        var activePositions = state.Positions.Values
            .Where(p => p.Quantity > 0m)
            .ToList();

        var pricedPositions = new List<(PositionState State, decimal CurrentPricePln, decimal MarketValuePln, string PriceSource)>(activePositions.Count);
        decimal holdingsMarketValuePln = 0m;
        decimal openCostBasisPln = 0m;

        foreach (var pos in activePositions)
        {
            (decimal currentPricePln, string priceSource) = ResolveCurrentPricePln(pos, priceLookup, fxLookup, state.TxFxFallback);
            decimal marketValuePln = pos.Quantity * currentPricePln;
            holdingsMarketValuePln += marketValuePln;
            openCostBasisPln += pos.CostBasisPln;
            pricedPositions.Add((pos, currentPricePln, marketValuePln, priceSource));
        }

        var holdings = new List<HoldingItem>(pricedPositions.Count);
        foreach (var (pos, currentPricePln, marketValuePln, priceSource) in pricedPositions.OrderByDescending(p => p.MarketValuePln))
        {
            decimal avgBuyPricePln = pos.CostBasisPln / pos.Quantity;
            decimal profitLossPln = marketValuePln - pos.CostBasisPln;
            decimal profitLossPercent = pos.CostBasisPln > 0m
                ? profitLossPln / pos.CostBasisPln
                : 0m;
            decimal weightPercent = holdingsMarketValuePln > 0m
                ? marketValuePln / holdingsMarketValuePln
                : 0m;

            holdings.Add(new HoldingItem(
                pos.Ticker,
                pos.AssetClass,
                pos.Quantity,
                avgBuyPricePln,
                currentPricePln,
                marketValuePln,
                profitLossPln,
                profitLossPercent,
                weightPercent,
                pos.Currency,
                priceSource));
        }

        decimal unrealizedProfitLossPln = holdingsMarketValuePln - openCostBasisPln;
        decimal totalProfitLossPln = unrealizedProfitLossPln + state.RealizedProfitLossPln;
        decimal totalPortfolioValuePln = holdingsMarketValuePln + Math.Max(0m, state.AvailableCashPln);

        decimal returnDenominator = state.PeakExternalCapitalPln > 0m
            ? state.PeakExternalCapitalPln
            : Math.Max(openCostBasisPln, state.ClosedCostBasisPln);

        decimal totalProfitLossPercent = returnDenominator > 0m
            ? totalProfitLossPln / returnDenominator
            : 0m;

        var summary = new PortfolioSummary(
            totalPortfolioValuePln,
            holdingsMarketValuePln,
            openCostBasisPln,
            state.NetDepositedCapitalPln,
            unrealizedProfitLossPln,
            state.RealizedProfitLossPln,
            totalProfitLossPln,
            totalProfitLossPercent,
            state.AvailableCashPln,
            state.TotalDividendsAndInterestPln);

        return new PortfolioSnapshot(summary, holdings);
    }

    public IReadOnlyList<decimal> CalculateHistoricalValuesPln(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyList<DateOnly> checkpointDates)
    {
        if (checkpointDates.Count == 0)
        {
            return Array.Empty<decimal>();
        }

        var values = new decimal[checkpointDates.Count];
        if (transactions.Count == 0)
        {
            return values;
        }

        var ordered = OrderChronologically(transactions).ToList();
        var state = new LedgerReplayState();
        var baseFxOnly = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };

        int txIndex = 0;
        for (int i = 0; i < checkpointDates.Count; i++)
        {
            DateOnly cutoff = checkpointDates[i];
            while (txIndex < ordered.Count && ordered[txIndex].Date <= cutoff)
            {
                ApplyTransaction(state, ordered[txIndex]);
                txIndex++;
            }

            decimal holdingsMarketValuePln = 0m;
            foreach (var pos in state.Positions.Values)
            {
                if (pos.Quantity <= 0m)
                {
                    continue;
                }

                decimal fallbackFx = TryResolveFxRate(pos.LastTradeCurrency, baseFxOnly, state.TxFxFallback, pos) ?? 1m;
                holdingsMarketValuePln += pos.Quantity * (pos.LastTradePrice * fallbackFx);
            }

            values[i] = holdingsMarketValuePln + Math.Max(0m, state.AvailableCashPln);
        }

        return values;
    }

    private static IOrderedEnumerable<InvestmentTransaction> OrderChronologically(
        IEnumerable<InvestmentTransaction> transactions) =>
        transactions
            .OrderBy(t => t.Date)
            .ThenBy(t => GetSameDayPriority(t.Type))
            .ThenBy(t => t.Id);

    private static void ApplyTransaction(LedgerReplayState state, InvestmentTransaction tx)
    {
        string ticker = NormalizeTicker(tx.Ticker);
        string currency = NormalizeCurrency(tx.Currency);
        decimal fxRate = tx.ExchangeRateToPln > 0m ? tx.ExchangeRateToPln : 1m;
        if (!string.Equals(currency, BaseCurrency, StringComparison.OrdinalIgnoreCase) && tx.ExchangeRateToPln > 0m)
        {
            state.TxFxFallback[currency] = tx.ExchangeRateToPln;
        }

        switch (tx.Type)
        {
            case InvestmentTxType.Buy:
                if (tx.Quantity <= 0m || string.IsNullOrEmpty(ticker))
                {
                    return;
                }

                // Buy commission is capitalized into cost basis so average buy price reflects breakeven.
                decimal buyCostPln = (tx.Quantity * tx.UnitPrice + tx.Fee) * fxRate;
                if (!state.Positions.TryGetValue(ticker, out var buyPos))
                {
                    buyPos = new PositionState { Ticker = ticker };
                    state.Positions[ticker] = buyPos;
                }

                buyPos.AssetClass = tx.AssetClass;
                buyPos.Currency = currency;
                buyPos.Quantity += tx.Quantity;
                buyPos.CostBasisPln += buyCostPln;
                buyPos.LastTradePrice = tx.UnitPrice;
                buyPos.LastTradeCurrency = currency;
                buyPos.LastTradeFxRate = fxRate;

                state.AvailableCashPln -= buyCostPln;
                break;

            case InvestmentTxType.Sell:
                if (tx.Quantity <= 0m || string.IsNullOrEmpty(ticker))
                {
                    return;
                }

                if (!state.Positions.TryGetValue(ticker, out var sellPos) || sellPos.Quantity <= 0m)
                {
                    return;
                }

                decimal soldQty = Math.Min(tx.Quantity, sellPos.Quantity);
                decimal soldRatio = soldQty / tx.Quantity;
                decimal effectiveProceedsPln = ((soldQty * tx.UnitPrice) - (tx.Fee * soldRatio) - (tx.Tax * soldRatio)) * fxRate;
                state.AvailableCashPln += effectiveProceedsPln;

                // Clear exact remaining cost basis on full close to avoid decimal division dust.
                decimal removedCostPln = soldQty == sellPos.Quantity
                    ? sellPos.CostBasisPln
                    : (sellPos.CostBasisPln / sellPos.Quantity) * soldQty;

                sellPos.Quantity -= soldQty;
                sellPos.CostBasisPln -= removedCostPln;
                sellPos.LastTradePrice = tx.UnitPrice;
                sellPos.LastTradeCurrency = currency;
                sellPos.LastTradeFxRate = fxRate;

                state.RealizedProfitLossPln += effectiveProceedsPln - removedCostPln;
                state.ClosedCostBasisPln += removedCostPln;
                break;

            case InvestmentTxType.Dividend:
            case InvestmentTxType.Interest:
                decimal passiveGross = tx.Quantity > 0m ? tx.Quantity * tx.UnitPrice : tx.UnitPrice;
                decimal passiveNetPln = (passiveGross - tx.Fee - tx.Tax) * fxRate;
                state.RealizedProfitLossPln += passiveNetPln;
                state.TotalDividendsAndInterestPln += passiveNetPln;
                state.AvailableCashPln += passiveNetPln;
                break;

            case InvestmentTxType.Deposit:
                decimal depositGross = tx.Quantity > 0m ? tx.Quantity * tx.UnitPrice : tx.UnitPrice;
                decimal depositGrossPln = depositGross * fxRate;
                decimal depositFeePln = tx.Fee * fxRate;
                state.AvailableCashPln += depositGrossPln - depositFeePln;
                state.NetDepositedCapitalPln += depositGrossPln;
                state.RealizedProfitLossPln -= depositFeePln;
                break;

            case InvestmentTxType.Withdrawal:
                decimal withdrawalGross = tx.Quantity > 0m ? tx.Quantity * tx.UnitPrice : tx.UnitPrice;
                decimal withdrawalGrossPln = withdrawalGross * fxRate;
                decimal withdrawalFeePln = tx.Fee * fxRate;
                state.AvailableCashPln -= withdrawalGrossPln + withdrawalFeePln;
                state.NetDepositedCapitalPln -= withdrawalGrossPln;
                state.RealizedProfitLossPln -= withdrawalFeePln;
                break;
        }

        // Track peak out-of-pocket capital (deposits plus any unrecorded cash deficit) for stable ROI.
        decimal externalCapitalPln = state.NetDepositedCapitalPln + Math.Max(0m, -state.AvailableCashPln);
        if (externalCapitalPln > state.PeakExternalCapitalPln)
        {
            state.PeakExternalCapitalPln = externalCapitalPln;
        }
    }

    public static int GetSameDayPriority(InvestmentTxType type) => type switch
    {
        InvestmentTxType.Deposit => 0,
        InvestmentTxType.Buy => 1,
        InvestmentTxType.Dividend => 2,
        InvestmentTxType.Interest => 3,
        InvestmentTxType.Sell => 4,
        InvestmentTxType.Withdrawal => 5,
        _ => 6
    };

    private static (decimal PricePln, string PriceSource) ResolveCurrentPricePln(
        PositionState pos,
        Dictionary<string, MarketPriceEntry> priceLookup,
        Dictionary<string, decimal> fxLookup,
        Dictionary<string, decimal> txFxFallback)
    {
        if (priceLookup.TryGetValue(pos.Ticker, out var marketPrice))
        {
            string priceCurrency = NormalizeCurrency(marketPrice.Currency);
            decimal? fxRate = TryResolveFxRate(priceCurrency, fxLookup, txFxFallback, pos);
            if (fxRate.HasValue)
            {
                string source = marketPrice.IsManualOverride ? "Manual" : "Live";
                return (marketPrice.Price * fxRate.Value, source);
            }
        }

        decimal fallbackFx = TryResolveFxRate(pos.LastTradeCurrency, fxLookup, txFxFallback, pos) ?? 1m;
        return (pos.LastTradePrice * fallbackFx, "Last Trade");
    }

    private static decimal? TryResolveFxRate(
        string currency,
        Dictionary<string, decimal> fxLookup,
        Dictionary<string, decimal> txFxFallback,
        PositionState pos)
    {
        string normalized = NormalizeCurrency(currency);
        if (fxLookup.TryGetValue(normalized, out decimal rate) && rate > 0m)
        {
            return rate;
        }

        if (txFxFallback.TryGetValue(normalized, out decimal txRate) && txRate > 0m)
        {
            return txRate;
        }

        if (string.Equals(normalized, pos.LastTradeCurrency, StringComparison.OrdinalIgnoreCase) && pos.LastTradeFxRate > 0m)
        {
            return pos.LastTradeFxRate;
        }

        return null;
    }

    private static string NormalizeTicker(string? ticker) =>
        string.IsNullOrWhiteSpace(ticker) ? string.Empty : ticker.Trim().ToUpperInvariant();

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? BaseCurrency : currency.Trim().ToUpperInvariant();
}
