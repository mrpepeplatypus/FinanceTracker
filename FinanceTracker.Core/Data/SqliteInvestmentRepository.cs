using FinanceTracker.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinanceTracker.Core.Data;

public sealed class SqliteInvestmentRepository : IInvestmentRepository
{
    private readonly Func<InvestmentsDbContext> _contextFactory;

    public SqliteInvestmentRepository(Func<InvestmentsDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await DatabaseInitializer.InitializeAsync(db, cancellationToken);
    }

    public async Task<IReadOnlyList<InvestmentTransaction>> GetAllTransactionsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        return await db.Transactions
            .AsNoTracking()
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<InvestmentTransaction> AddTransactionAsync(
        InvestmentTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        NormalizeTransaction(transaction);

        await using var db = _contextFactory();
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync(cancellationToken);
        return transaction;
    }

    public async Task UpdateTransactionAsync(
        InvestmentTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        NormalizeTransaction(transaction);

        await using var db = _contextFactory();
        var existing = await db.Transactions.FirstOrDefaultAsync(t => t.Id == transaction.Id, cancellationToken);
        if (existing is null)
        {
            return;
        }

        existing.Date = transaction.Date;
        existing.Type = transaction.Type;
        existing.Ticker = transaction.Ticker;
        existing.AssetClass = transaction.AssetClass;
        existing.Quantity = transaction.Quantity;
        existing.UnitPrice = transaction.UnitPrice;
        existing.Currency = transaction.Currency;
        existing.ExchangeRateToPln = transaction.ExchangeRateToPln;
        existing.Fee = transaction.Fee;
        existing.Tax = transaction.Tax;
        existing.Notes = transaction.Notes;

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteTransactionAsync(int transactionId, CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var existing = await db.Transactions.FirstOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (existing is null)
        {
            return;
        }

        db.Transactions.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, MarketPriceEntry>> GetAllMarketPricesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var prices = await db.MarketPrices.AsNoTracking().ToListAsync(cancellationToken);
        var result = new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var price in prices)
        {
            result[price.Ticker.Trim().ToUpperInvariant()] = price;
        }

        return result;
    }

    public Task UpsertMarketPriceAsync(
        MarketPriceEntry entry,
        CancellationToken cancellationToken = default) =>
        UpsertMarketPricesAsync(new[] { entry }, cancellationToken);

    public async Task UpsertMarketPricesAsync(
        IEnumerable<MarketPriceEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var normalizedEntries = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Ticker))
            .GroupBy(e => e.Ticker.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();

        if (normalizedEntries.Count == 0)
        {
            return;
        }

        await using var db = _contextFactory();
        var tickers = normalizedEntries.Select(e => e.Ticker.Trim().ToUpperInvariant()).ToList();
        var existingByTicker = await db.MarketPrices
            .Where(p => tickers.Contains(p.Ticker))
            .ToDictionaryAsync(p => p.Ticker, StringComparer.OrdinalIgnoreCase, cancellationToken);

        foreach (var entry in normalizedEntries)
        {
            string ticker = entry.Ticker.Trim().ToUpperInvariant();
            string currency = string.IsNullOrWhiteSpace(entry.Currency) ? "PLN" : entry.Currency.Trim().ToUpperInvariant();
            DateTime updatedAt = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc;

            if (!existingByTicker.TryGetValue(ticker, out var existing))
            {
                var created = new MarketPriceEntry
                {
                    Ticker = ticker,
                    Price = entry.Price,
                    Currency = currency,
                    UpdatedAtUtc = updatedAt,
                    IsManualOverride = entry.IsManualOverride
                };
                db.MarketPrices.Add(created);
                existingByTicker[ticker] = created;
            }
            else
            {
                existing.Price = entry.Price;
                existing.Currency = currency;
                existing.UpdatedAtUtc = updatedAt;
                existing.IsManualOverride = entry.IsManualOverride;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteMarketPriceAsync(string ticker, CancellationToken cancellationToken = default)
    {
        string normalized = ticker.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        await using var db = _contextFactory();
        var existing = await db.MarketPrices.FirstOrDefaultAsync(p => p.Ticker == normalized, cancellationToken);
        if (existing is null)
        {
            return;
        }

        db.MarketPrices.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, decimal>> GetAllFxRatesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var rates = await db.FxRates.AsNoTracking().ToListAsync(cancellationToken);
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["PLN"] = 1m
        };
        foreach (var rate in rates)
        {
            result[rate.Currency.Trim().ToUpperInvariant()] = rate.RateToPln;
        }

        return result;
    }

    public Task UpsertFxRateAsync(FxRateEntry entry, CancellationToken cancellationToken = default) =>
        UpsertFxRatesAsync(new[] { entry }, cancellationToken);

    public async Task UpsertFxRatesAsync(
        IEnumerable<FxRateEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var normalizedEntries = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Currency))
            .GroupBy(e => e.Currency.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();

        if (normalizedEntries.Count == 0)
        {
            return;
        }

        await using var db = _contextFactory();
        var currencies = normalizedEntries.Select(e => e.Currency.Trim().ToUpperInvariant()).ToList();
        var existingByCurrency = await db.FxRates
            .Where(r => currencies.Contains(r.Currency))
            .ToDictionaryAsync(r => r.Currency, StringComparer.OrdinalIgnoreCase, cancellationToken);

        foreach (var entry in normalizedEntries)
        {
            string currency = entry.Currency.Trim().ToUpperInvariant();
            DateTime updatedAt = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc;

            if (!existingByCurrency.TryGetValue(currency, out var existing))
            {
                var created = new FxRateEntry
                {
                    Currency = currency,
                    RateToPln = entry.RateToPln,
                    UpdatedAtUtc = updatedAt
                };
                db.FxRates.Add(created);
                existingByCurrency[currency] = created;
            }
            else
            {
                existing.RateToPln = entry.RateToPln;
                existing.UpdatedAtUtc = updatedAt;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MarketPriceHistoryEntry>> GetAllMarketPriceHistoryAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var rows = await db.MarketPriceHistory
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(h => h.Ticker, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.PriceDate)
            .ToList();
    }

    public async Task<IReadOnlyList<MarketPriceHistoryEntry>> GetAllMarketPriceHistoryAsync(
        string ticker,
        CancellationToken cancellationToken = default)
    {
        string normalized = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(normalized))
        {
            return Array.Empty<MarketPriceHistoryEntry>();
        }

        await using var db = _contextFactory();
        var rows = await db.MarketPriceHistory
            .AsNoTracking()
            .Where(h => h.Ticker == normalized)
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(h => h.PriceDate)
            .ToList();
    }

    public async Task UpsertMarketPriceHistoryAsync(
        IEnumerable<MarketPriceHistoryEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var normalizedEntries = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Ticker) && e.ClosePrice > 0m)
            .Select(e => new MarketPriceHistoryEntry
            {
                Ticker = e.Ticker.Trim().ToUpperInvariant(),
                PriceDate = e.PriceDate,
                ClosePrice = e.ClosePrice,
                Currency = string.IsNullOrWhiteSpace(e.Currency) ? "PLN" : e.Currency.Trim().ToUpperInvariant()
            })
            .GroupBy(e => (e.Ticker, e.PriceDate))
            .Select(g => g.Last())
            .ToList();

        if (normalizedEntries.Count == 0)
        {
            return;
        }

        var tickers = normalizedEntries
            .Select(e => e.Ticker)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        DateOnly minDate = normalizedEntries.Min(e => e.PriceDate);
        DateOnly maxDate = normalizedEntries.Max(e => e.PriceDate);

        await using var db = _contextFactory();
        var existingRows = await db.MarketPriceHistory
            .Where(h => tickers.Contains(h.Ticker) && h.PriceDate >= minDate && h.PriceDate <= maxDate)
            .ToListAsync(cancellationToken);

        var existingByKey = new Dictionary<(string Ticker, DateOnly Date), MarketPriceHistoryEntry>(existingRows.Count);
        foreach (var row in existingRows)
        {
            existingByKey[(row.Ticker.Trim().ToUpperInvariant(), row.PriceDate)] = row;
        }

        foreach (var entry in normalizedEntries)
        {
            var key = (entry.Ticker, entry.PriceDate);
            if (!existingByKey.TryGetValue(key, out var existing))
            {
                db.MarketPriceHistory.Add(entry);
                existingByKey[key] = entry;
            }
            else
            {
                existing.ClosePrice = entry.ClosePrice;
                existing.Currency = entry.Currency;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, PolishBondTermsEntry>> GetAllPolishBondTermsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var terms = await db.PolishBondTerms.AsNoTracking().ToListAsync(cancellationToken);
        var result = new Dictionary<string, PolishBondTermsEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in terms)
        {
            result[item.Ticker.Trim().ToUpperInvariant()] = item;
        }

        return result;
    }

    public async Task UpsertPolishBondTermsAsync(
        PolishBondTermsEntry entry,
        CancellationToken cancellationToken = default)
    {
        string ticker = entry.Ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(ticker))
        {
            return;
        }

        DateTime updatedAt = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc;

        await using var db = _contextFactory();
        var existing = await db.PolishBondTerms.FirstOrDefaultAsync(b => b.Ticker == ticker, cancellationToken);
        if (existing is null)
        {
            db.PolishBondTerms.Add(new PolishBondTermsEntry
            {
                Ticker = ticker,
                FirstYearRatePercent = entry.FirstYearRatePercent,
                MarginPercent = entry.MarginPercent,
                ReferenceOrCpiPercent = entry.ReferenceOrCpiPercent,
                UpdatedAtUtc = updatedAt
            });
        }
        else
        {
            existing.FirstYearRatePercent = entry.FirstYearRatePercent;
            existing.MarginPercent = entry.MarginPercent;
            existing.ReferenceOrCpiPercent = entry.ReferenceOrCpiPercent;
            existing.UpdatedAtUtc = updatedAt;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static void NormalizeTransaction(InvestmentTransaction tx)
    {
        tx.Ticker = string.IsNullOrWhiteSpace(tx.Ticker)
            ? string.Empty
            : tx.Ticker.Trim().ToUpperInvariant();
        tx.Currency = string.IsNullOrWhiteSpace(tx.Currency)
            ? "PLN"
            : tx.Currency.Trim().ToUpperInvariant();
        tx.ExchangeRateToPln = tx.ExchangeRateToPln > 0m ? tx.ExchangeRateToPln : 1m;
        tx.Notes = tx.Notes?.Trim() ?? string.Empty;
    }
}
