using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class PortfolioCalculator : IPortfolioCalculator
{
    private const string BaseCurrency = "PLN";

    private readonly IPolishBondCalculator? _bondCalculator;
    private readonly Func<DateOnly> _todayProvider;

    private readonly record struct OpenLot(DateOnly PurchaseDate, decimal Quantity);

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
        public DateOnly LastTradeDate { get; set; }
        public List<OpenLot> Lots { get; } = new();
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

    public PortfolioCalculator(
        IPolishBondCalculator? bondCalculator = null,
        Func<DateOnly>? todayProvider = null)
    {
        _bondCalculator = bondCalculator;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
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
            currentFxRates ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase),
            bondTerms: null,
            valuationDate: null);
    }

    public PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates) =>
        Calculate(transactions, currentPrices, currentFxRates, bondTerms: null, valuationDate: null);

    public PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms,
        DateOnly? valuationDate = null)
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

        Dictionary<string, decimal> fxLookup = BuildFxLookup(currentFxRates);
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup = BuildBondTermsLookup(bondTerms);
        DateOnly effectiveValuationDate = valuationDate ?? _todayProvider();

        var state = new LedgerReplayState();

        // Order same-day entries logically so a backdated buy still precedes a same-day sell.
        foreach (var tx in OrderChronologically(transactions))
        {
            ApplyTransaction(state, tx);
        }

        return BuildSnapshotFromState(
            state,
            pos => ResolveCurrentValuationPln(
                pos,
                priceLookup,
                fxLookup,
                state.TxFxFallback,
                bondTermsLookup,
                effectiveValuationDate));
    }

    public PortfolioSnapshot CalculateHistoricalSnapshot(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        DateOnly cutoffDate,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, decimal>? fallbackFxRates = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
    {
        Dictionary<string, decimal> fxLookup = BuildFxLookup(fallbackFxRates);
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup = BuildBondTermsLookup(bondTerms);
        Dictionary<string, MarketPriceHistoryEntry[]>? historyIndex = BuildSortedHistoryIndex(priceHistory);

        var state = new LedgerReplayState();
        foreach (var tx in OrderChronologically(transactions))
        {
            if (tx.Date > cutoffDate)
            {
                break;
            }

            ApplyTransaction(state, tx);
        }

        return BuildSnapshotFromState(
            state,
            pos =>
            {
                MarketPriceHistoryEntry? latestEntry = FindLatestHistoryOnOrBefore(historyIndex, pos.Ticker, cutoffDate);
                return EvaluateHistoricalPositionPln(
                    pos,
                    latestEntry,
                    fxLookup,
                    state.TxFxFallback,
                    bondTermsLookup,
                    cutoffDate);
            });
    }

    public IReadOnlyList<decimal> CalculateHistoricalValuesPln(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyList<DateOnly> checkpointDates,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, decimal>? fallbackFxRates = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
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

        bool isMonotonic = true;
        for (int i = 1; i < checkpointDates.Count; i++)
        {
            if (checkpointDates[i] < checkpointDates[i - 1])
            {
                isMonotonic = false;
                break;
            }
        }

        if (!isMonotonic)
        {
            for (int i = 0; i < checkpointDates.Count; i++)
            {
                values[i] = CalculateHistoricalSnapshot(
                    transactions,
                    checkpointDates[i],
                    priceHistory,
                    fallbackFxRates,
                    bondTerms).Summary.TotalPortfolioValuePln;
            }

            return values;
        }

        var ordered = OrderChronologically(transactions).ToList();
        var state = new LedgerReplayState();
        Dictionary<string, decimal> fxLookup = BuildFxLookup(fallbackFxRates);
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup = BuildBondTermsLookup(bondTerms);
        Dictionary<string, MarketPriceHistoryEntry[]>? historyIndex = BuildSortedHistoryIndex(priceHistory);
        Dictionary<string, int>? historyCursors = historyIndex is not null
            ? new Dictionary<string, int>(historyIndex.Count, StringComparer.OrdinalIgnoreCase)
            : null;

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

                MarketPriceHistoryEntry? latestEntry = AdvanceHistoryCursor(historyIndex, historyCursors, pos.Ticker, cutoff);
                (_, decimal marketValuePln, _) = EvaluateHistoricalPositionPln(
                    pos,
                    latestEntry,
                    fxLookup,
                    state.TxFxFallback,
                    bondTermsLookup,
                    cutoff);

                holdingsMarketValuePln += marketValuePln;
            }

            values[i] = holdingsMarketValuePln + Math.Max(0m, state.AvailableCashPln);
        }

        return values;
    }

    private static PortfolioSnapshot BuildSnapshotFromState(
        LedgerReplayState state,
        Func<PositionState, (decimal CurrentPricePln, decimal MarketValuePln, string PriceSource)> valuatePosition)
    {
        var activePositions = state.Positions.Values
            .Where(p => p.Quantity > 0m)
            .ToList();

        var pricedPositions = new List<(PositionState State, decimal CurrentPricePln, decimal MarketValuePln, string PriceSource)>(activePositions.Count);
        decimal holdingsMarketValuePln = 0m;
        decimal openCostBasisPln = 0m;

        foreach (var pos in activePositions)
        {
            (decimal currentPricePln, decimal marketValuePln, string priceSource) = valuatePosition(pos);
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
                buyPos.LastTradeDate = tx.Date;
                buyPos.Lots.Add(new OpenLot(tx.Date, tx.Quantity));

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
                sellPos.LastTradeDate = tx.Date;
                ConsumeFifoLots(sellPos.Lots, soldQty, sellPos.Quantity <= 0m);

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

    private static void ConsumeFifoLots(List<OpenLot> lots, decimal soldQty, bool isPositionClosed)
    {
        if (isPositionClosed)
        {
            lots.Clear();
            return;
        }

        decimal remaining = soldQty;
        while (remaining > 0m && lots.Count > 0)
        {
            OpenLot oldest = lots[0];
            if (oldest.Quantity <= remaining)
            {
                remaining -= oldest.Quantity;
                lots.RemoveAt(0);
            }
            else
            {
                lots[0] = oldest with { Quantity = oldest.Quantity - remaining };
                remaining = 0m;
            }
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

    private (decimal PricePln, decimal MarketValuePln, string PriceSource) ResolveCurrentValuationPln(
        PositionState pos,
        Dictionary<string, MarketPriceEntry> priceLookup,
        Dictionary<string, decimal> fxLookup,
        Dictionary<string, decimal> txFxFallback,
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup,
        DateOnly valuationDate)
    {
        bool hasQuote = priceLookup.TryGetValue(pos.Ticker, out MarketPriceEntry? marketPrice);
        if (hasQuote && marketPrice!.IsManualOverride)
        {
            decimal? manualFx = TryResolveFxRate(marketPrice.Currency, fxLookup, txFxFallback, pos);
            if (manualFx.HasValue)
            {
                decimal manualUnitPln = marketPrice.Price * manualFx.Value;
                return (manualUnitPln, pos.Quantity * manualUnitPln, "Manual");
            }
        }

        if (_bondCalculator is not null &&
            _bondCalculator.TryParseTicker(pos.Ticker, out ParsedPolishBond? parsedBond) &&
            parsedBond is not null &&
            pos.Lots.Count > 0)
        {
            PolishBondTermsEntry? customTerms = null;
            bondTermsLookup?.TryGetValue(pos.Ticker, out customTerms);
            decimal totalBondPln = EvaluateBondLotsPln(pos.Lots, parsedBond, valuationDate, customTerms);
            return (totalBondPln / pos.Quantity, totalBondPln, "Bond Accrual");
        }

        if (hasQuote && !marketPrice!.IsManualOverride)
        {
            decimal? liveFx = TryResolveFxRate(marketPrice.Currency, fxLookup, txFxFallback, pos);
            if (liveFx.HasValue)
            {
                decimal liveUnitPln = marketPrice.Price * liveFx.Value;
                return (liveUnitPln, pos.Quantity * liveUnitPln, "Live");
            }
        }

        decimal fallbackFx = TryResolveFxRate(pos.LastTradeCurrency, fxLookup, txFxFallback, pos) ?? 1m;
        decimal lastTradeUnitPln = pos.LastTradePrice * fallbackFx;
        return (lastTradeUnitPln, pos.Quantity * lastTradeUnitPln, "Last Trade");
    }

    private (decimal PricePln, decimal MarketValuePln, string PriceSource) EvaluateHistoricalPositionPln(
        PositionState pos,
        MarketPriceHistoryEntry? latestHistoryEntry,
        Dictionary<string, decimal> fxLookup,
        Dictionary<string, decimal> txFxFallback,
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup,
        DateOnly cutoffDate)
    {
        if (_bondCalculator is not null &&
            _bondCalculator.TryParseTicker(pos.Ticker, out ParsedPolishBond? parsedBond) &&
            parsedBond is not null &&
            pos.Lots.Count > 0)
        {
            PolishBondTermsEntry? customTerms = null;
            bondTermsLookup?.TryGetValue(pos.Ticker, out customTerms);
            decimal totalBondPln = EvaluateBondLotsPln(pos.Lots, parsedBond, cutoffDate, customTerms);
            return (totalBondPln / pos.Quantity, totalBondPln, "Bond Accrual");
        }

        // Ignore lookback bars older than the latest trade so trade-day valuations are never replaced by stale closes.
        if (latestHistoryEntry is not null &&
            latestHistoryEntry.PriceDate >= pos.LastTradeDate &&
            latestHistoryEntry.ClosePrice > 0m)
        {
            decimal? historicalFx = TryResolveHistoricalFxRate(
                latestHistoryEntry.Currency,
                txFxFallback,
                fxLookup,
                pos);
            if (historicalFx.HasValue)
            {
                decimal unitPln = latestHistoryEntry.ClosePrice * historicalFx.Value;
                return (unitPln, pos.Quantity * unitPln, "Historical");
            }
        }

        decimal fallbackFx = TryResolveHistoricalFxRate(pos.LastTradeCurrency, txFxFallback, fxLookup, pos) ?? 1m;
        decimal lastTradeUnitPln = pos.LastTradePrice * fallbackFx;
        return (lastTradeUnitPln, pos.Quantity * lastTradeUnitPln, "Last Trade");
    }

    private decimal EvaluateBondLotsPln(
        List<OpenLot> lots,
        ParsedPolishBond parsedBond,
        DateOnly valuationDate,
        PolishBondTermsEntry? customTerms)
    {
        decimal total = 0m;
        foreach (var lot in lots)
        {
            decimal unitPln = _bondCalculator!.CalculateUnitValuePln(parsedBond, lot.PurchaseDate, valuationDate, customTerms);
            total += lot.Quantity * unitPln;
        }

        return total;
    }

    private static Dictionary<string, decimal> BuildFxLookup(IReadOnlyDictionary<string, decimal>? fxRates)
    {
        var fxLookup = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };

        if (fxRates is null)
        {
            return fxLookup;
        }

        foreach (var pair in fxRates)
        {
            string key = NormalizeCurrency(pair.Key);
            if (pair.Value > 0m)
            {
                fxLookup[key] = pair.Value;
            }
        }

        return fxLookup;
    }

    private static Dictionary<string, PolishBondTermsEntry>? BuildBondTermsLookup(
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        if (bondTerms is null || bondTerms.Count == 0)
        {
            return null;
        }

        var lookup = new Dictionary<string, PolishBondTermsEntry>(bondTerms.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in bondTerms)
        {
            string key = NormalizeTicker(pair.Key);
            if (!string.IsNullOrEmpty(key))
            {
                lookup[key] = pair.Value;
            }
        }

        return lookup;
    }

    private static Dictionary<string, MarketPriceHistoryEntry[]>? BuildSortedHistoryIndex(
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory)
    {
        if (priceHistory is null || priceHistory.Count == 0)
        {
            return null;
        }

        var grouped = new Dictionary<string, SortedDictionary<DateOnly, MarketPriceHistoryEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in priceHistory)
        {
            string ticker = NormalizeTicker(entry.Ticker);
            if (string.IsNullOrEmpty(ticker) || entry.ClosePrice <= 0m)
            {
                continue;
            }

            if (!grouped.TryGetValue(ticker, out var byDate))
            {
                byDate = new SortedDictionary<DateOnly, MarketPriceHistoryEntry>();
                grouped[ticker] = byDate;
            }

            byDate[entry.PriceDate] = entry;
        }

        if (grouped.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, MarketPriceHistoryEntry[]>(grouped.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (ticker, byDate) in grouped)
        {
            result[ticker] = byDate.Values.ToArray();
        }

        return result;
    }

    private static MarketPriceHistoryEntry? FindLatestHistoryOnOrBefore(
        Dictionary<string, MarketPriceHistoryEntry[]>? historyIndex,
        string ticker,
        DateOnly cutoffDate)
    {
        if (historyIndex is null || !historyIndex.TryGetValue(ticker, out MarketPriceHistoryEntry[]? series) || series.Length == 0)
        {
            return null;
        }

        int lo = 0;
        int hi = series.Length - 1;
        int match = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (series[mid].PriceDate <= cutoffDate)
            {
                match = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return match >= 0 ? series[match] : null;
    }

    private static MarketPriceHistoryEntry? AdvanceHistoryCursor(
        Dictionary<string, MarketPriceHistoryEntry[]>? historyIndex,
        Dictionary<string, int>? cursors,
        string ticker,
        DateOnly cutoffDate)
    {
        if (historyIndex is null || cursors is null ||
            !historyIndex.TryGetValue(ticker, out MarketPriceHistoryEntry[]? series) ||
            series.Length == 0)
        {
            return null;
        }

        if (!cursors.TryGetValue(ticker, out int idx))
        {
            idx = -1;
        }

        while (idx + 1 < series.Length && series[idx + 1].PriceDate <= cutoffDate)
        {
            idx++;
        }

        cursors[ticker] = idx;
        return idx >= 0 ? series[idx] : null;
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

    private static decimal? TryResolveHistoricalFxRate(
        string currency,
        Dictionary<string, decimal> txFxFallback,
        Dictionary<string, decimal> fxLookup,
        PositionState pos)
    {
        string normalized = NormalizeCurrency(currency);
        if (string.Equals(normalized, BaseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return 1m;
        }

        if (txFxFallback.TryGetValue(normalized, out decimal txRate) && txRate > 0m)
        {
            return txRate;
        }

        if (string.Equals(normalized, pos.LastTradeCurrency, StringComparison.OrdinalIgnoreCase) && pos.LastTradeFxRate > 0m)
        {
            return pos.LastTradeFxRate;
        }

        if (fxLookup.TryGetValue(normalized, out decimal liveRate) && liveRate > 0m)
        {
            return liveRate;
        }

        return null;
    }

    private static string NormalizeTicker(string? ticker) =>
        string.IsNullOrWhiteSpace(ticker) ? string.Empty : ticker.Trim().ToUpperInvariant();

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? BaseCurrency : currency.Trim().ToUpperInvariant();
}
