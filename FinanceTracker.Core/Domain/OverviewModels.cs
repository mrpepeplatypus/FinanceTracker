namespace FinanceTracker.Core.Domain;

public enum OverviewPeriod
{
    Month,
    SixMonths,
    YearToDate,
    OneYear,
    AllTime
}

public sealed record MonthlyCashFlowBar(
    int Year,
    int Month,
    decimal IncomePln,
    decimal SpendingPln)
{
    public decimal BalancePln => IncomePln - SpendingPln;
}

public sealed record CategoryRankingItem(
    int Rank,
    string Name,
    decimal TotalPln,
    decimal SharePercent,
    string ColorHex,
    double RelativeBarRatio);

public sealed record WalletHistoryPoint(
    DateOnly Date,
    decimal ValuePln,
    bool IsPeriodStartMarker,
    bool IsCurrentMarketSnapshot);

public sealed record InvestmentGrowthSummary(
    decimal CurrentPortfolioValuePln,
    decimal HoldingsMarketValuePln,
    decimal AvailableCashPln,
    decimal StartValuePln,
    decimal EndValuePln,
    decimal WalletGrowthPln,
    decimal WalletGrowthPercent,
    bool HasWalletGrowthPercent,
    decimal PeriodProfitLossPln,
    decimal PeriodReturnPercent,
    decimal TotalProfitLossPln,
    decimal TotalProfitLossPercent,
    decimal PeriodNetContributionsPln,
    decimal PeriodDividendsAndInterestPln,
    int PeriodTransactionCount,
    bool HasInvestments,
    IReadOnlyList<WalletHistoryPoint> HistoryPoints)
{
    public bool IsWalletGrowthPositive => WalletGrowthPln >= 0m;
    public bool IsPeriodProfit => PeriodProfitLossPln >= 0m;
    public bool IsTotalProfit => TotalProfitLossPln >= 0m;
    public bool IsCashNegative => AvailableCashPln < 0m;
}

public sealed record OverviewSnapshot(
    OverviewPeriod Period,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    int ChartYear,
    decimal TotalIncomePln,
    decimal TotalSpendingPln,
    decimal NetBalancePln,
    decimal SavingsRatePercent,
    bool HasIncomeForSavingsRate,
    int ActiveCashFlowMonths,
    IReadOnlyList<MonthlyCashFlowBar> YearlyMonthlyBars,
    decimal ChartYearTotalIncomePln,
    decimal ChartYearTotalSpendingPln,
    IReadOnlyList<CategoryRankingItem> TopSpendings,
    IReadOnlyList<CategoryRankingItem> TopIncomes,
    InvestmentGrowthSummary Investments)
{
    public bool IsBalancePositive => NetBalancePln >= 0m;
    public decimal ChartYearNetBalancePln => ChartYearTotalIncomePln - ChartYearTotalSpendingPln;
    public bool IsChartYearBalancePositive => ChartYearNetBalancePln >= 0m;
    public bool HasMonthlyChartData => YearlyMonthlyBars.Any(b => b.IncomePln > 0m || b.SpendingPln > 0m);
}
