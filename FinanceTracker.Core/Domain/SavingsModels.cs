namespace FinanceTracker.Core.Domain;

public sealed record SavingsGoalProgress(
    SavingsGoal Goal,
    decimal SavedAmount,
    decimal RemainingAmount,
    decimal CompletionRatio,
    decimal ClampedProgressPercent,
    int DaysRemaining,
    int TotalPeriodDays,
    bool IsCompleted,
    bool IsOverdue);

public sealed record SavingsSummary(
    decimal TotalBalancePln,
    decimal AllocatedToGoalsPln,
    decimal UnallocatedBalancePln,
    decimal TotalGoalsTargetPln,
    decimal OverallCompletionRatio,
    decimal MonthlyDepositsPln,
    decimal MonthlyWithdrawalsPln,
    decimal MonthlyNetChangePln,
    int ActiveGoalsCount,
    int CompletedGoalsCount);

public sealed record SavingsSnapshot(
    SavingsSummary Summary,
    IReadOnlyList<SavingsGoalProgress> GoalProgress);

