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
}

