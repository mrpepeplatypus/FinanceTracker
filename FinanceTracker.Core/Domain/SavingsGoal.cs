namespace FinanceTracker.Core.Domain;

public sealed class SavingsGoal
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal TargetAmount { get; set; }
    public SavingsPeriodType PeriodType { get; set; } = SavingsPeriodType.Monthly;
    public DateOnly? StartDate { get; set; }
    public DateOnly? TargetDate { get; set; }
    public string ColorHex { get; set; } = "#2ECC71";
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
