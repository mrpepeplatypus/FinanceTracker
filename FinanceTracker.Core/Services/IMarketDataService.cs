using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed record MarketQuote(
    string Ticker,
    decimal Price,
    string Currency,
    AssetClass? SuggestedAssetClass,
    DateTime QuotedAtUtc);

public interface IMarketDataService
{
    Task<MarketQuote?> GetQuoteAsync(string ticker, CancellationToken cancellationToken = default);
    Task<MarketQuote?> GetHistoricalCloseAsync(string ticker, DateOnly date, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MarketPriceHistoryEntry>> GetHistoricalSeriesAsync(
        string ticker,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MarketPriceHistoryEntry>>(Array.Empty<MarketPriceHistoryEntry>());
}

