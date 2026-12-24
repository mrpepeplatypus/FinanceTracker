using FinanceTracker.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinanceTracker.Core.Data;

public sealed class SqliteSavingsRepository : ISavingsRepository
{
    private readonly Func<InvestmentsDbContext> _contextFactory;

    public SqliteSavingsRepository(Func<InvestmentsDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await DatabaseInitializer.InitializeAsync(db, cancellationToken);
    }

    public async Task<IReadOnlyList<SavingsGoal>> GetAllGoalsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var goals = await db.SavingsGoals
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return goals
            .OrderBy(g => g.TargetDate.HasValue ? 0 : 1)
            .ThenBy(g => g.TargetDate ?? DateOnly.MaxValue)
            .ThenBy(g => g.Id)
            .ToList();
    }

    public async Task<SavingsGoal> AddGoalAsync(SavingsGoal goal, CancellationToken cancellationToken = default)
    {
        NormalizeGoal(goal);
        if (goal.CreatedAtUtc == default)
        {
            goal.CreatedAtUtc = DateTime.UtcNow;
        }

        await using var db = _contextFactory();
        db.SavingsGoals.Add(goal);
        await db.SaveChangesAsync(cancellationToken);
        return goal;
    }

    public async Task UpdateGoalAsync(SavingsGoal goal, CancellationToken cancellationToken = default)
    {
        NormalizeGoal(goal);

        await using var db = _contextFactory();
        var existing = await db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == goal.Id, cancellationToken);
        if (existing is null)
        {
            return;
        }

        existing.Name = goal.Name;
        existing.TargetAmount = goal.TargetAmount;
        existing.PeriodType = goal.PeriodType;
        existing.StartDate = goal.StartDate;
        existing.TargetDate = goal.TargetDate;
        existing.ColorHex = goal.ColorHex;
        existing.Notes = goal.Notes;

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteGoalAsync(int goalId, CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var linked = await db.SavingsTransactions
            .Where(t => t.GoalId == goalId)
            .ToListAsync(cancellationToken);

        if (linked.Count > 0)
        {
            db.SavingsTransactions.RemoveRange(linked);
        }

        var existing = await db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == goalId, cancellationToken);
        if (existing is not null)
        {
            db.SavingsGoals.Remove(existing);
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SavingsTransaction>> GetAllTransactionsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        return await db.SavingsTransactions
            .AsNoTracking()
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<SavingsTransaction> AddTransactionAsync(
        SavingsTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        transaction.Notes = transaction.Notes?.Trim() ?? string.Empty;
        if (transaction.CreatedAtUtc == default)
        {
            transaction.CreatedAtUtc = DateTime.UtcNow;
        }

        await using var db = _contextFactory();
        db.SavingsTransactions.Add(transaction);
        await db.SaveChangesAsync(cancellationToken);
        return transaction;
    }

    public async Task DeleteTransactionAsync(int transactionId, CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        var existing = await db.SavingsTransactions.FirstOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (existing is null)
        {
            return;
        }

        db.SavingsTransactions.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static void NormalizeGoal(SavingsGoal goal)
    {
        goal.Name = goal.Name?.Trim() ?? string.Empty;
        goal.ColorHex = string.IsNullOrWhiteSpace(goal.ColorHex) ? "#2ECC71" : goal.ColorHex.Trim();
        goal.Notes = goal.Notes?.Trim() ?? string.Empty;
        if (goal.PeriodType == SavingsPeriodType.Indefinite)
        {
            goal.StartDate = null;
            goal.TargetDate = null;
        }
    }
}
