namespace FinanceTracker.Core.Domain;

public sealed class MarketPriceEntry
{
    public string Ticker { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string Currency { get; set; } = "PLN";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsManualOverride { get; set; } = true;
}

