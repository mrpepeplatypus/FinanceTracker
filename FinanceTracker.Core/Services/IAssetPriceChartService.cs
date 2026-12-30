using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public interface IAssetPriceChartService
{
    AssetPriceChartSnapshot BuildSnapshot(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyCollection<MarketPriceHistoryEntry> priceHistory,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms,
        AssetPriceFilterMode filterMode,
        string? selectedCountryCode,
        IReadOnlySet<string>? enabledSeriesKeys,
        DateOnly today);
}

