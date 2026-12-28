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
}

