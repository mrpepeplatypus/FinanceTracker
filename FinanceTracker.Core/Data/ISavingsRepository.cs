using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Data;

public interface ISavingsRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavingsGoal>> GetAllGoalsAsync(CancellationToken cancellationToken = default);
    Task<SavingsGoal> AddGoalAsync(SavingsGoal goal, CancellationToken cancellationToken = default);
    Task UpdateGoalAsync(SavingsGoal goal, CancellationToken cancellationToken = default);
    Task DeleteGoalAsync(int goalId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavingsTransaction>> GetAllTransactionsAsync(CancellationToken cancellationToken = default);
    Task<SavingsTransaction> AddTransactionAsync(SavingsTransaction transaction, CancellationToken cancellationToken = default);
    Task DeleteTransactionAsync(int transactionId, CancellationToken cancellationToken = default);
}

