namespace FinanceTracker.Core.Domain;

public sealed class SavingsTransaction
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public SavingsTxType Type { get; set; }
    public decimal Amount { get; set; }
    public int? GoalId { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

