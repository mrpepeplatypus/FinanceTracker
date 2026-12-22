namespace FinanceTracker.Core.Domain;

public sealed record PortfolioSummary(
    decimal TotalPortfolioValuePln,
    decimal HoldingsMarketValuePln,
    decimal CostBasisPln,
    decimal NetDepositedCapitalPln,
    decimal UnrealizedProfitLossPln,
    decimal RealizedProfitLossPln,
    decimal TotalProfitLossPln,
    decimal TotalProfitLossPercent,
    decimal AvailableCashPln,
    decimal TotalDividendsAndInterestPln)
{
    public bool IsProfit => TotalProfitLossPln >= 0m;
    public bool IsUnrealizedProfit => UnrealizedProfitLossPln >= 0m;
    public bool IsRealizedProfit => RealizedProfitLossPln >= 0m;
    public bool IsCashNegative => AvailableCashPln < 0m;
}

public sealed record PortfolioSnapshot(
    PortfolioSummary Summary,
    IReadOnlyList<HoldingItem> Holdings);

