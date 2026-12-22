namespace FinanceTracker.Core.Domain;

public sealed class CashFlowItem
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public CashFlowKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public DateTime? LastEditedUtc { get; set; }
    public string? ColorHex { get; set; }
    public int SortOrder { get; set; }
}

