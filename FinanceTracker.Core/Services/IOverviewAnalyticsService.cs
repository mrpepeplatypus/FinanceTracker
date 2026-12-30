using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public interface IOverviewAnalyticsService
{
    OverviewSnapshot BuildSnapshot(
        IReadOnlyCollection<CashFlowItem> cashFlowItems,
        IReadOnlyCollection<InvestmentTransaction> investmentTransactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        OverviewPeriod period,
        int chartYear,
        DateOnly today,
        IReadOnlyCollection<SavingsGoal>? savingsGoals = null,
        IReadOnlyCollection<SavingsTransaction>? savingsTransactions = null,
        DateOnly? selectedMonth = null,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null);
}
