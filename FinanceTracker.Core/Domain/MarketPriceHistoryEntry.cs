namespace FinanceTracker.Core.Domain;

public sealed class MarketPriceHistoryEntry
{
    public string Ticker { get; set; } = string.Empty;
    public DateOnly PriceDate { get; set; }
    public decimal ClosePrice { get; set; }
    public string Currency { get; set; } = "PLN";
}

