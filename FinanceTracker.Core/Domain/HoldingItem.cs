namespace FinanceTracker.Core.Domain;

public sealed record HoldingItem(
    string Ticker,
    AssetClass AssetClass,
    decimal Quantity,
    decimal AverageBuyPricePln,
    decimal CurrentPricePln,
    decimal MarketValuePln,
    decimal ProfitLossPln,
    decimal ProfitLossPercent,
    decimal PortfolioWeightPercent,
    string Currency = "PLN",
    string PriceSource = "Last Trade")
{
    public bool IsProfit => ProfitLossPln >= 0m;
}

