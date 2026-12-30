namespace FinanceTracker.Core.Domain;

public enum PolishBondType
{
    Edo = 0,
    Coi = 1,
    Tos = 2,
    Ror = 3
}

public enum PolishBondPayoutMode
{
    AnnualCompounding = 0,
    AnnualPayout = 1,
    MonthlyPayout = 2
}

public sealed record ParsedPolishBond(
    string Ticker,
    PolishBondType Type,
    int MaturityMonth,
    int MaturityYear)
{
    public int TenorYears => Type switch
    {
        PolishBondType.Edo => 10,
        PolishBondType.Coi => 4,
        PolishBondType.Tos => 3,
        PolishBondType.Ror => 1,
        _ => 1
    };

    public PolishBondPayoutMode PayoutMode => Type switch
    {
        PolishBondType.Edo or PolishBondType.Tos => PolishBondPayoutMode.AnnualCompounding,
        PolishBondType.Coi => PolishBondPayoutMode.AnnualPayout,
        _ => PolishBondPayoutMode.MonthlyPayout
    };

    public bool UsesVariableIndex => Type != PolishBondType.Tos;

    public DateOnly EstimatedIssueDate => new(Math.Max(1, MaturityYear - TenorYears), MaturityMonth, 1);

    public DateOnly EstimatedMaturityDate => new(MaturityYear, MaturityMonth, 1);
}

public sealed class PolishBondTermsEntry
{
    public string Ticker { get; set; } = string.Empty;
    public decimal FirstYearRatePercent { get; set; }
    public decimal MarginPercent { get; set; }
    public decimal ReferenceOrCpiPercent { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

