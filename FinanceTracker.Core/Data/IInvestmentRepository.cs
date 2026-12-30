using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Data;

public interface IInvestmentRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InvestmentTransaction>> GetAllTransactionsAsync(CancellationToken cancellationToken = default);
    Task<InvestmentTransaction> AddTransactionAsync(InvestmentTransaction transaction, CancellationToken cancellationToken = default);
    Task UpdateTransactionAsync(InvestmentTransaction transaction, CancellationToken cancellationToken = default);
    Task DeleteTransactionAsync(int transactionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, MarketPriceEntry>> GetAllMarketPricesAsync(CancellationToken cancellationToken = default);
    Task UpsertMarketPriceAsync(MarketPriceEntry entry, CancellationToken cancellationToken = default);
    async Task UpsertMarketPricesAsync(IEnumerable<MarketPriceEntry> entries, CancellationToken cancellationToken = default)
    {
        foreach (var entry in entries)
        {
            await UpsertMarketPriceAsync(entry, cancellationToken);
        }
    }
    Task DeleteMarketPriceAsync(string ticker, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, decimal>> GetAllFxRatesAsync(CancellationToken cancellationToken = default);
    Task UpsertFxRateAsync(FxRateEntry entry, CancellationToken cancellationToken = default);
    async Task UpsertFxRatesAsync(IEnumerable<FxRateEntry> entries, CancellationToken cancellationToken = default)
    {
        foreach (var entry in entries)
        {
            await UpsertFxRateAsync(entry, cancellationToken);
        }
    }

    Task<IReadOnlyList<MarketPriceHistoryEntry>> GetAllMarketPriceHistoryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MarketPriceHistoryEntry>>(Array.Empty<MarketPriceHistoryEntry>());

    async Task<IReadOnlyList<MarketPriceHistoryEntry>> GetAllMarketPriceHistoryAsync(
        string ticker,
        CancellationToken cancellationToken = default)
    {
        string normalized = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        var all = await GetAllMarketPriceHistoryAsync(cancellationToken);
        return all
            .Where(h => string.Equals(h.Ticker, normalized, StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.PriceDate)
            .ToList();
    }

    Task UpsertMarketPriceHistoryAsync(IEnumerable<MarketPriceHistoryEntry> entries, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task<IReadOnlyDictionary<string, PolishBondTermsEntry>> GetAllPolishBondTermsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, PolishBondTermsEntry>>(
            new Dictionary<string, PolishBondTermsEntry>(StringComparer.OrdinalIgnoreCase));

    Task UpsertPolishBondTermsAsync(PolishBondTermsEntry entry, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

