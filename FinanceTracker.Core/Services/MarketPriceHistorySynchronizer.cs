using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public static class MarketPriceHistorySynchronizer
{
    public static async Task<IReadOnlyList<MarketPriceHistoryEntry>> SyncMissingHistoryAsync(
        IInvestmentRepository repository,
        IMarketDataService? marketDataService,
        IPolishBondCalculator? bondCalculator,
        IReadOnlyCollection<InvestmentTransaction> transactions,
        DateOnly today,
        IReadOnlyCollection<string>? filterTickers = null,
        CancellationToken cancellationToken = default)
    {
        if (marketDataService is null || transactions.Count == 0)
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        HashSet<string>? allowedTickers = filterTickers is { Count: > 0 }
            ? new HashSet<string>(
                filterTickers.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim().ToUpperInvariant()),
                StringComparer.OrdinalIgnoreCase)
            : null;

        var boundsByTicker = new Dictionary<string, (DateOnly MinTxDate, DateOnly MaxTxDate)>(StringComparer.OrdinalIgnoreCase);
        foreach (var tx in transactions)
        {
            if (tx.Type is not (InvestmentTxType.Buy or InvestmentTxType.Sell) ||
                string.IsNullOrWhiteSpace(tx.Ticker))
            {
                continue;
            }

            string ticker = tx.Ticker.Trim().ToUpperInvariant();
            if (allowedTickers is not null && !allowedTickers.Contains(ticker))
            {
                continue;
            }

            if (bondCalculator is not null && bondCalculator.IsPolishTreasuryBond(ticker))
            {
                continue;
            }

            if (boundsByTicker.TryGetValue(ticker, out var bounds))
            {
                DateOnly minDate = tx.Date < bounds.MinTxDate ? tx.Date : bounds.MinTxDate;
                DateOnly maxDate = tx.Date > bounds.MaxTxDate ? tx.Date : bounds.MaxTxDate;
                boundsByTicker[ticker] = (minDate, maxDate);
            }
            else
            {
                boundsByTicker[ticker] = (tx.Date, tx.Date);
            }
        }

        if (boundsByTicker.Count == 0)
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        var existingHistory = await repository.GetAllMarketPriceHistoryAsync(cancellationToken);
        var existingBounds = new Dictionary<string, (DateOnly MinDate, DateOnly MaxDate)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in existingHistory)
        {
            string ticker = entry.Ticker.Trim().ToUpperInvariant();
            if (existingBounds.TryGetValue(ticker, out var bounds))
            {
                DateOnly minDate = entry.PriceDate < bounds.MinDate ? entry.PriceDate : bounds.MinDate;
                DateOnly maxDate = entry.PriceDate > bounds.MaxDate ? entry.PriceDate : bounds.MaxDate;
                existingBounds[ticker] = (minDate, maxDate);
            }
            else
            {
                existingBounds[ticker] = (entry.PriceDate, entry.PriceDate);
            }
        }

        var fetchRanges = new List<(string Ticker, DateOnly FromDate, DateOnly ToDate)>();
        foreach (var (ticker, txBounds) in boundsByTicker)
        {
            DateOnly desiredEnd = txBounds.MaxTxDate > today ? txBounds.MaxTxDate : today;
            if (!existingBounds.TryGetValue(ticker, out var cachedBounds))
            {
                fetchRanges.Add((ticker, txBounds.MinTxDate, desiredEnd));
                continue;
            }

            // Allow a 4-day cushion at the start and 2-day cushion at the tail for weekends and market holidays.
            if (cachedBounds.MinDate > txBounds.MinTxDate.AddDays(4))
            {
                fetchRanges.Add((ticker, txBounds.MinTxDate, cachedBounds.MinDate));
            }

            if (cachedBounds.MaxDate < desiredEnd.AddDays(-2))
            {
                fetchRanges.Add((ticker, cachedBounds.MaxDate, desiredEnd));
            }
        }

        if (fetchRanges.Count == 0)
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        using var throttle = new SemaphoreSlim(4);
        var tasks = fetchRanges.Select(async range =>
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                return await marketDataService.GetHistoricalSeriesAsync(
                    range.Ticker,
                    range.FromDate,
                    range.ToDate,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return Array.Empty<MarketPriceHistoryEntry>();
            }
            finally
            {
                throttle.Release();
            }
        });

        IReadOnlyList<MarketPriceHistoryEntry>[] batches = await Task.WhenAll(tasks);
        var collected = new List<MarketPriceHistoryEntry>();
        foreach (var batch in batches)
        {
            if (batch.Count > 0)
            {
                collected.AddRange(batch);
            }
        }

        if (collected.Count > 0)
        {
            await repository.UpsertMarketPriceHistoryAsync(collected, cancellationToken);
        }

        return collected;
    }
}

