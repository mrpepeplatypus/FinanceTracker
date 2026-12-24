using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public interface ISavingsCalculator
{
    SavingsSnapshot Calculate(
        IReadOnlyList<SavingsGoal> goals,
        IReadOnlyList<SavingsTransaction> transactions,
        DateOnly today);
}

