using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class AssetPriceChartService : IAssetPriceChartService
{
    public const string AverageSeriesKey = "__AVERAGE__";
    private const string BaseCurrency = "PLN";
    private const int TargetSyntheticTimelineSamples = 160;

    private readonly IPolishBondCalculator? _bondCalculator;

    private readonly record struct TradeAnchor(
        DateOnly Date,
        decimal UnitPrice,
        string Currency,
        decimal FxRateToPln)
    {
        public decimal PricePln => UnitPrice * FxRateToPln;
    }

    private readonly record struct OpenBondLot(DateOnly PurchaseDate, decimal Quantity);

    public AssetPriceChartService(IPolishBondCalculator? bondCalculator = null)
    {
        _bondCalculator = bondCalculator;
    }

    public AssetPriceChartSnapshot BuildSnapshot(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyCollection<MarketPriceHistoryEntry> priceHistory,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms,
        AssetPriceFilterMode filterMode,
        string? selectedCountryCode,
        IReadOnlySet<string>? enabledSeriesKeys,
        DateOnly today)
    {
        var tradeTxs = transactions
            .Where(t => t.Type is InvestmentTxType.Buy or InvestmentTxType.Sell &&
                        t.Quantity > 0m &&
                        !string.IsNullOrWhiteSpace(t.Ticker))
            .OrderBy(t => t.Date)
            .ThenBy(t => PortfolioCalculator.GetSameDayPriority(t.Type))
            .ThenBy(t => t.Id)
            .ToList();

        var txsByTicker = new Dictionary<string, List<InvestmentTransaction>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tx in tradeTxs)
        {
            string ticker = tx.Ticker.Trim().ToUpperInvariant();
            if (!txsByTicker.TryGetValue(ticker, out var list))
            {
                list = new List<InvestmentTransaction>();
                txsByTicker[ticker] = list;
            }

            list.Add(tx);
        }

        var activeTickers = txsByTicker
            .Where(kvp => kvp.Value.Any(t => t.Type == InvestmentTxType.Buy))
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (activeTickers.Count == 0)
        {
            return new AssetPriceChartSnapshot(
                Array.Empty<DateOnly>(),
                Array.Empty<AssetCountryOption>(),
                null,
                Array.Empty<AssetPriceSeriesModel>(),
                Array.Empty<string>(),
                Array.Empty<AssetPriceSeriesModel>(),
                HasPortfolioAssets: false);
        }

        Dictionary<string, MarketPriceHistoryEntry[]> historyByTicker = BuildHistoryLookup(priceHistory, txsByTicker.Keys);
        Dictionary<string, MarketPriceEntry> priceLookup = BuildPriceLookup(currentPrices);
        Dictionary<string, decimal> fxLookup = BuildFxLookup(currentFxRates);
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup = BuildBondTermsLookup(bondTerms);

        DateOnly[] timeline = BuildUnifiedTimeline(activeTickers, historyByTicker, today);
        var dateToIndex = new Dictionary<DateOnly, int>(timeline.Length);
        for (int i = 0; i < timeline.Length; i++)
        {
            dateToIndex[timeline[i]] = i;
        }

        var allAssetSeries = new List<AssetPriceSeriesModel>(activeTickers.Count);
        foreach (var (ticker, tickerTxs) in activeTickers)
        {
            historyByTicker.TryGetValue(ticker, out MarketPriceHistoryEntry[]? tickerHistory);
            AssetPriceSeriesModel series = BuildSingleAssetSeries(
                ticker,
                tickerTxs,
                tickerHistory ?? Array.Empty<MarketPriceHistoryEntry>(),
                timeline,
                dateToIndex,
                priceLookup,
                fxLookup,
                bondTermsLookup,
                today);

            if (series.Points.Count > 0)
            {
                allAssetSeries.Add(series);
            }
        }

        if (allAssetSeries.Count == 0)
        {
            return new AssetPriceChartSnapshot(
                Array.Empty<DateOnly>(),
                Array.Empty<AssetCountryOption>(),
                null,
                Array.Empty<AssetPriceSeriesModel>(),
                Array.Empty<string>(),
                Array.Empty<AssetPriceSeriesModel>(),
                HasPortfolioAssets: false);
        }

        AssetPriceSeriesModel averageSeries = BuildAverageSeries(allAssetSeries, timeline);

        var stockAndEtfSeries = allAssetSeries
            .Where(s => s.AssetClass is AssetClass.Stock or AssetClass.Etf)
            .ToList();

        var countrySource = stockAndEtfSeries.Count > 0 ? stockAndEtfSeries : allAssetSeries;
        var availableCountries = countrySource
            .GroupBy(s => s.CountryCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AssetCountryOption(g.Key.ToUpperInvariant(), g.Count()))
            .OrderByDescending(c => c.AssetCount)
            .ThenBy(c => c.CountryCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? effectiveCountry = null;
        if (availableCountries.Count > 0)
        {
            effectiveCountry = !string.IsNullOrWhiteSpace(selectedCountryCode) &&
                               availableCountries.Any(c => string.Equals(c.CountryCode, selectedCountryCode.Trim(), StringComparison.OrdinalIgnoreCase))
                ? selectedCountryCode.Trim().ToUpperInvariant()
                : availableCountries[0].CountryCode;
        }

        List<AssetPriceSeriesModel> candidateSeries;
        List<string> defaultKeys;

        switch (filterMode)
        {
            case AssetPriceFilterMode.AllStocks:
                candidateSeries = new List<AssetPriceSeriesModel>(stockAndEtfSeries.Count + 1);
                candidateSeries.AddRange(stockAndEtfSeries);
                if (stockAndEtfSeries.Count > 0)
                {
                    candidateSeries.Add(averageSeries);
                }

                defaultKeys = stockAndEtfSeries.Select(s => s.SeriesKey).ToList();
                break;

            case AssetPriceFilterMode.ByCountry:
                candidateSeries = effectiveCountry is null
                    ? new List<AssetPriceSeriesModel>()
                    : countrySource
                        .Where(s => string.Equals(s.CountryCode, effectiveCountry, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                defaultKeys = candidateSeries.Select(s => s.SeriesKey).ToList();
                break;

            case AssetPriceFilterMode.BondsOnly:
                candidateSeries = allAssetSeries
                    .Where(s => s.AssetClass == AssetClass.Bond)
                    .ToList();
                defaultKeys = candidateSeries.Select(s => s.SeriesKey).ToList();
                break;

            case AssetPriceFilterMode.AverageAll:
            default:
                candidateSeries = new List<AssetPriceSeriesModel>(allAssetSeries.Count + 1) { averageSeries };
                candidateSeries.AddRange(allAssetSeries);
                defaultKeys = new List<string> { AverageSeriesKey };
                break;
        }

        HashSet<string> activeSet = enabledSeriesKeys is not null
            ? new HashSet<string>(enabledSeriesKeys, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(defaultKeys, StringComparer.OrdinalIgnoreCase);

        var visibleSeries = candidateSeries
            .Where(s => activeSet.Contains(s.SeriesKey))
            .ToList();

        return new AssetPriceChartSnapshot(
            timeline,
            availableCountries,
            effectiveCountry,
            candidateSeries,
            defaultKeys,
            visibleSeries,
            HasPortfolioAssets: true);
    }

    private AssetPriceSeriesModel BuildSingleAssetSeries(
        string ticker,
        List<InvestmentTransaction> tickerTxs,
        MarketPriceHistoryEntry[] history,
        DateOnly[] timeline,
        Dictionary<DateOnly, int> dateToIndex,
        Dictionary<string, MarketPriceEntry> currentPrices,
        Dictionary<string, decimal> currentFxRates,
        Dictionary<string, PolishBondTermsEntry>? bondTermsLookup,
        DateOnly today)
    {
        var buyTxs = tickerTxs.Where(t => t.Type == InvestmentTxType.Buy).ToList();
        InvestmentTransaction latestBuy = buyTxs[^1];
        DateOnly firstBuyDate = buyTxs[0].Date;

        ParsedPolishBond? parsedBond = null;
        bool isPolishBond = _bondCalculator is not null &&
                            _bondCalculator.TryParseTicker(ticker, out parsedBond) &&
                            parsedBond is not null;

        AssetClass assetClass = isPolishBond ? AssetClass.Bond : latestBuy.AssetClass;
        string primaryCurrency = isPolishBond
            ? BaseCurrency
            : NormalizeCurrency(latestBuy.Currency);
        string countryCode = AssetCountryResolver.ResolveCountryCode(
            ticker,
            assetClass,
            primaryCurrency,
            _bondCalculator);

        DateOnly startDate = !isPolishBond && history.Length > 0 && history[0].PriceDate < firstBuyDate
            ? history[0].PriceDate
            : firstBuyDate;

        PolishBondTermsEntry? customBondTerms = null;
        if (isPolishBond)
        {
            bondTermsLookup?.TryGetValue(ticker, out customBondTerms);
        }

        var points = new List<AssetPriceDataPoint>(timeline.Length);
        var priceByDateIndex = new Dictionary<int, decimal>(timeline.Length);
        var txFxFallback = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };
        // Seed earliest transaction FX per currency so pre-purchase lookback bars never fall back to 1:1 FX when offline.
        foreach (var tx in tickerTxs)
        {
            string txCurr = NormalizeCurrency(tx.Currency);
            if (!string.Equals(txCurr, BaseCurrency, StringComparison.OrdinalIgnoreCase) &&
                tx.ExchangeRateToPln > 0m &&
                !txFxFallback.ContainsKey(txCurr))
            {
                txFxFallback[txCurr] = tx.ExchangeRateToPln;
            }
        }

        var openBondLots = new List<OpenBondLot>();
        TradeAnchor? lastTrade = null;

        int txCursor = 0;
        int histCursor = -1;

        for (int i = 0; i < timeline.Length; i++)
        {
            DateOnly d = timeline[i];

            while (txCursor < tickerTxs.Count && tickerTxs[txCursor].Date <= d)
            {
                InvestmentTransaction tx = tickerTxs[txCursor++];
                string txCurr = NormalizeCurrency(tx.Currency);
                decimal txFx = tx.ExchangeRateToPln > 0m ? tx.ExchangeRateToPln : 1m;
                if (!string.Equals(txCurr, BaseCurrency, StringComparison.OrdinalIgnoreCase) && tx.ExchangeRateToPln > 0m)
                {
                    txFxFallback[txCurr] = tx.ExchangeRateToPln;
                }

                lastTrade = new TradeAnchor(tx.Date, tx.UnitPrice, txCurr, txFx);

                if (isPolishBond)
                {
                    if (tx.Type == InvestmentTxType.Buy)
                    {
                        openBondLots.Add(new OpenBondLot(tx.Date, tx.Quantity));
                    }
                    else if (tx.Type == InvestmentTxType.Sell)
                    {
                        ConsumeBondLots(openBondLots, tx.Quantity);
                    }
                }
            }

            while (histCursor + 1 < history.Length && history[histCursor + 1].PriceDate <= d)
            {
                histCursor++;
            }

            if (d < startDate)
            {
                continue;
            }

            decimal? resolvedPricePln = null;
            bool isFinalCurrentPoint = i == timeline.Length - 1 && d >= today;

            if (isFinalCurrentPoint &&
                currentPrices.TryGetValue(ticker, out MarketPriceEntry? currentQuote) &&
                (currentQuote.IsManualOverride || !isPolishBond))
            {
                decimal? fx = ResolveCurrentFx(currentQuote.Currency, currentFxRates, txFxFallback, lastTrade);
                if (fx.HasValue)
                {
                    resolvedPricePln = currentQuote.Price * fx.Value;
                }
            }

            if (!resolvedPricePln.HasValue && isPolishBond)
            {
                if (openBondLots.Count > 0)
                {
                    decimal totalVal = 0m;
                    decimal totalQty = 0m;
                    foreach (var lot in openBondLots)
                    {
                        totalVal += lot.Quantity * _bondCalculator!.CalculateUnitValuePln(parsedBond!, lot.PurchaseDate, d, customBondTerms);
                        totalQty += lot.Quantity;
                    }

                    resolvedPricePln = totalQty > 0m ? totalVal / totalQty : PolishTreasuryBondCalculator.FaceValuePln;
                }
                else
                {
                    resolvedPricePln = _bondCalculator!.CalculateUnitValuePln(parsedBond!, firstBuyDate, d, customBondTerms);
                }
            }

            if (!resolvedPricePln.HasValue)
            {
                MarketPriceHistoryEntry? histEntry = histCursor >= 0 ? history[histCursor] : null;
                if (histEntry is not null && (lastTrade is null || histEntry.PriceDate >= lastTrade.Value.Date))
                {
                    decimal? histFx = ResolveHistoricalFx(histEntry.Currency, txFxFallback, currentFxRates, lastTrade);
                    if (histFx.HasValue)
                    {
                        resolvedPricePln = histEntry.ClosePrice * histFx.Value;
                    }
                }

                if (!resolvedPricePln.HasValue && lastTrade.HasValue)
                {
                    resolvedPricePln = lastTrade.Value.PricePln;
                }

                if (!resolvedPricePln.HasValue && histEntry is not null)
                {
                    decimal histFx = ResolveHistoricalFx(histEntry.Currency, txFxFallback, currentFxRates, lastTrade) ?? 1m;
                    resolvedPricePln = histEntry.ClosePrice * histFx;
                }
            }

            if (resolvedPricePln.HasValue)
            {
                decimal rounded = Math.Round(resolvedPricePln.Value, 4, MidpointRounding.AwayFromZero);
                points.Add(new AssetPriceDataPoint(i, d, rounded));
                priceByDateIndex[i] = rounded;
            }
        }

        var buyMarkers = new List<AssetBuyMarker>(buyTxs.Count);
        foreach (var buyTx in buyTxs)
        {
            if (!dateToIndex.TryGetValue(buyTx.Date, out int dateIdx))
            {
                continue;
            }

            decimal fallbackBuyPln = buyTx.UnitPrice * (buyTx.ExchangeRateToPln > 0m ? buyTx.ExchangeRateToPln : 1m);
            decimal linePricePln = priceByDateIndex.TryGetValue(dateIdx, out decimal lp) ? lp : fallbackBuyPln;

            buyMarkers.Add(new AssetBuyMarker(
                buyTx.Id,
                ticker,
                dateIdx,
                buyTx.Date,
                buyTx.Quantity,
                buyTx.UnitPrice,
                NormalizeCurrency(buyTx.Currency),
                buyTx.TotalPln,
                linePricePln));
        }

        return new AssetPriceSeriesModel(
            ticker,
            ticker,
            IsAverageSeries: false,
            countryCode,
            assetClass,
            points,
            buyMarkers);
    }

    private static AssetPriceSeriesModel BuildAverageSeries(
        List<AssetPriceSeriesModel> allAssetSeries,
        DateOnly[] timeline)
    {
        int earliestStartIndex = allAssetSeries.Min(s => s.Points[0].DateIndex);
        var perSeriesLookup = new List<(decimal InitialPricePln, Dictionary<int, decimal> ByIndex)>(allAssetSeries.Count);

        foreach (var series in allAssetSeries)
        {
            var dict = new Dictionary<int, decimal>(series.Points.Count);
            foreach (var pt in series.Points)
            {
                dict[pt.DateIndex] = pt.PricePln;
            }

            perSeriesLookup.Add((series.Points[0].PricePln, dict));
        }

        var avgPoints = new List<AssetPriceDataPoint>(timeline.Length - earliestStartIndex);
        var avgByIndex = new Dictionary<int, decimal>(timeline.Length - earliestStartIndex);

        // Anchor pre-purchase dates at each asset's initial unit price so mid-timeline purchases do not cause composition cliffs.
        for (int i = earliestStartIndex; i < timeline.Length; i++)
        {
            decimal sum = 0m;
            for (int s = 0; s < perSeriesLookup.Count; s++)
            {
                var (initialPrice, byIndex) = perSeriesLookup[s];
                sum += byIndex.TryGetValue(i, out decimal val) ? val : initialPrice;
            }

            decimal avg = Math.Round(sum / perSeriesLookup.Count, 4, MidpointRounding.AwayFromZero);
            avgPoints.Add(new AssetPriceDataPoint(i, timeline[i], avg));
            avgByIndex[i] = avg;
        }

        var avgBuyMarkers = allAssetSeries
            .SelectMany(s => s.BuyMarkers)
            .OrderBy(m => m.Date)
            .ThenBy(m => m.TransactionId)
            .Select(m => m with
            {
                ChartLinePricePln = avgByIndex.TryGetValue(m.DateIndex, out decimal avgY)
                    ? avgY
                    : m.ChartLinePricePln
            })
            .ToList();

        return new AssetPriceSeriesModel(
            AverageSeriesKey,
            AverageSeriesKey,
            IsAverageSeries: true,
            AssetCountryResolver.GlobalCountryCode,
            AssetClass.Etf,
            avgPoints,
            avgBuyMarkers);
    }

    private static DateOnly[] BuildUnifiedTimeline(
        List<KeyValuePair<string, List<InvestmentTransaction>>> activeTickers,
        Dictionary<string, MarketPriceHistoryEntry[]> historyByTicker,
        DateOnly today)
    {
        var dates = new SortedSet<DateOnly> { today };

        foreach (var (_, txs) in activeTickers)
        {
            foreach (var tx in txs)
            {
                dates.Add(tx.Date);
            }
        }

        foreach (var series in historyByTicker.Values)
        {
            foreach (var entry in series)
            {
                dates.Add(entry.PriceDate);
            }
        }

        if (dates.Count >= 2)
        {
            DateOnly minDate = dates.Min;
            DateOnly maxDate = dates.Max;
            int totalSpanDays = maxDate.DayNumber - minDate.DayNumber;
            int stepDays = Math.Max(7, totalSpanDays / TargetSyntheticTimelineSamples);

            var existing = dates.ToArray();
            for (int i = 0; i < existing.Length - 1; i++)
            {
                int gap = existing[i + 1].DayNumber - existing[i].DayNumber;
                if (gap > stepDays)
                {
                    DateOnly cursor = existing[i].AddDays(stepDays);
                    while (cursor < existing[i + 1])
                    {
                        dates.Add(cursor);
                        cursor = cursor.AddDays(stepDays);
                    }
                }
            }
        }

        return dates.ToArray();
    }

    private static void ConsumeBondLots(List<OpenBondLot> lots, decimal soldQty)
    {
        decimal remaining = soldQty;
        while (remaining > 0m && lots.Count > 0)
        {
            OpenBondLot oldest = lots[0];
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

    private static Dictionary<string, MarketPriceHistoryEntry[]> BuildHistoryLookup(
        IReadOnlyCollection<MarketPriceHistoryEntry> priceHistory,
        IEnumerable<string> trackedTickers)
    {
        var tracked = new HashSet<string>(trackedTickers, StringComparer.OrdinalIgnoreCase);
        var grouped = new Dictionary<string, SortedDictionary<DateOnly, MarketPriceHistoryEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in priceHistory)
        {
            if (entry.ClosePrice <= 0m || string.IsNullOrWhiteSpace(entry.Ticker))
            {
                continue;
            }

            string ticker = entry.Ticker.Trim().ToUpperInvariant();
            if (!tracked.Contains(ticker))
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

        var result = new Dictionary<string, MarketPriceHistoryEntry[]>(grouped.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (ticker, byDate) in grouped)
        {
            result[ticker] = byDate.Values.ToArray();
        }

        return result;
    }

    private static Dictionary<string, MarketPriceEntry> BuildPriceLookup(
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices)
    {
        var lookup = new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in currentPrices)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                lookup[key.Trim().ToUpperInvariant()] = value;
            }
        }

        return lookup;
    }

    private static Dictionary<string, decimal> BuildFxLookup(IReadOnlyDictionary<string, decimal> currentFxRates)
    {
        var lookup = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            [BaseCurrency] = 1m
        };
        foreach (var (key, value) in currentFxRates)
        {
            if (!string.IsNullOrWhiteSpace(key) && value > 0m)
            {
                lookup[key.Trim().ToUpperInvariant()] = value;
            }
        }

        return lookup;
    }

    private static Dictionary<string, PolishBondTermsEntry>? BuildBondTermsLookup(
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        if (bondTerms is null || bondTerms.Count == 0)
        {
            return null;
        }

        var lookup = new Dictionary<string, PolishBondTermsEntry>(bondTerms.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in bondTerms)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                lookup[key.Trim().ToUpperInvariant()] = value;
            }
        }

        return lookup;
    }

    private static decimal? ResolveCurrentFx(
        string currency,
        Dictionary<string, decimal> fxLookup,
        Dictionary<string, decimal> txFxFallback,
        TradeAnchor? lastTrade)
    {
        string normalized = NormalizeCurrency(currency);
        if (fxLookup.TryGetValue(normalized, out decimal live) && live > 0m)
        {
            return live;
        }

        if (txFxFallback.TryGetValue(normalized, out decimal txRate) && txRate > 0m)
        {
            return txRate;
        }

        if (lastTrade.HasValue &&
            string.Equals(lastTrade.Value.Currency, normalized, StringComparison.OrdinalIgnoreCase) &&
            lastTrade.Value.FxRateToPln > 0m)
        {
            return lastTrade.Value.FxRateToPln;
        }

        return null;
    }

    private static decimal? ResolveHistoricalFx(
        string currency,
        Dictionary<string, decimal> txFxFallback,
        Dictionary<string, decimal> fxLookup,
        TradeAnchor? lastTrade)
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

        if (lastTrade.HasValue &&
            string.Equals(lastTrade.Value.Currency, normalized, StringComparison.OrdinalIgnoreCase) &&
            lastTrade.Value.FxRateToPln > 0m)
        {
            return lastTrade.Value.FxRateToPln;
        }

        if (fxLookup.TryGetValue(normalized, out decimal live) && live > 0m)
        {
            return live;
        }

        return null;
    }

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? BaseCurrency : currency.Trim().ToUpperInvariant();
}

