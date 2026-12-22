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
}

