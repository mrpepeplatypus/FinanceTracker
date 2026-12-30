using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public interface IPortfolioCalculator
{
    PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates);

    PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, decimal> currentPricesPln,
        IReadOnlyDictionary<string, decimal>? currentFxRates = null);

    PortfolioSnapshot Calculate(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms,
        DateOnly? valuationDate = null) =>
        Calculate(transactions, currentPrices, currentFxRates);

    PortfolioSnapshot CalculateHistoricalSnapshot(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        DateOnly cutoffDate,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, decimal>? fallbackFxRates = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null) =>
        Calculate(
            transactions.Where(t => t.Date <= cutoffDate).ToList(),
            new Dictionary<string, MarketPriceEntry>(StringComparer.OrdinalIgnoreCase),
            fallbackFxRates ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase),
            bondTerms,
            cutoffDate);

    IReadOnlyList<decimal> CalculateHistoricalValuesPln(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyList<DateOnly> checkpointDates,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, decimal>? fallbackFxRates = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
    {
        var results = new decimal[checkpointDates.Count];
        for (int i = 0; i < checkpointDates.Count; i++)
        {
            results[i] = CalculateHistoricalSnapshot(
                transactions,
                checkpointDates[i],
                priceHistory,
                fallbackFxRates,
                bondTerms).Summary.TotalPortfolioValuePln;
        }

        return results;
    }
}
