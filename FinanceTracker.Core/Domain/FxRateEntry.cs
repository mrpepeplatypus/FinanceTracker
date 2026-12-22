namespace FinanceTracker.Core.Domain;

public sealed class FxRateEntry
{
    public string Currency { get; set; } = "PLN";
    public decimal RateToPln { get; set; } = 1m;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

