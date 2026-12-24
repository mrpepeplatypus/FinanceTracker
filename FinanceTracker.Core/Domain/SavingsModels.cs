namespace FinanceTracker.Core.Domain;

public sealed record SavingsGoalProgress(
    SavingsGoal Goal,
    decimal SavedAmount,
    decimal RemainingAmount,
    decimal CompletionRatio,
    decimal ClampedProgressPercent,
    int? DaysRemaining,
    int? TotalPeriodDays,
    bool IsCompleted,
    bool IsOverdue,
    bool IsIndefinite);

public sealed record SavingsSummary(
    decimal TotalSavedPln,
    decimal TotalGoalsTargetPln,
    decimal TotalRemainingPln,
    decimal OverallCompletionRatio,
    decimal MonthlyDepositsPln,
    decimal MonthlyWithdrawalsPln,
    decimal MonthlyNetChangePln,
    int ActiveGoalsCount,
    int CompletedGoalsCount);

public sealed record SavingsSnapshot(
    SavingsSummary Summary,
    IReadOnlyList<SavingsGoalProgress> GoalProgress);
