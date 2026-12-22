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

    public async Task UpsertMarketPriceAsync(
        MarketPriceEntry entry,
        CancellationToken cancellationToken = default)
    {
        string ticker = entry.Ticker.Trim().ToUpperInvariant();
        string currency = string.IsNullOrWhiteSpace(entry.Currency) ? "PLN" : entry.Currency.Trim().ToUpperInvariant();

        await using var db = _contextFactory();
        var existing = await db.MarketPrices.FirstOrDefaultAsync(p => p.Ticker == ticker, cancellationToken);
        if (existing is null)
        {
            db.MarketPrices.Add(new MarketPriceEntry
            {
                Ticker = ticker,
                Price = entry.Price,
                Currency = currency,
                UpdatedAtUtc = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc,
                IsManualOverride = entry.IsManualOverride
            });
        }
        else
        {
            existing.Price = entry.Price;
            existing.Currency = currency;
            existing.UpdatedAtUtc = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc;
            existing.IsManualOverride = entry.IsManualOverride;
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

    public async Task UpsertFxRateAsync(FxRateEntry entry, CancellationToken cancellationToken = default)
    {
        string currency = entry.Currency.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(currency))
        {
            return;
        }

        await using var db = _contextFactory();
        var existing = await db.FxRates.FirstOrDefaultAsync(r => r.Currency == currency, cancellationToken);
        if (existing is null)
        {
            db.FxRates.Add(new FxRateEntry
            {
                Currency = currency,
                RateToPln = entry.RateToPln,
                UpdatedAtUtc = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc
            });
        }
        else
        {
            existing.RateToPln = entry.RateToPln;
            existing.UpdatedAtUtc = entry.UpdatedAtUtc == default ? DateTime.UtcNow : entry.UpdatedAtUtc;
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
