using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class SavingsCalculator : ISavingsCalculator
{
    public SavingsSnapshot Calculate(
        IReadOnlyList<SavingsGoal> goals,
        IReadOnlyList<SavingsTransaction> transactions,
        DateOnly today)
    {
        var goalBalances = new Dictionary<int, decimal>();
        decimal monthlyDeposits = 0m;
        decimal monthlyWithdrawals = 0m;

        foreach (var tx in transactions)
        {
            decimal signedAmount = tx.Type == SavingsTxType.Deposit ? tx.Amount : -tx.Amount;
            goalBalances[tx.GoalId] = goalBalances.GetValueOrDefault(tx.GoalId) + signedAmount;

            if (tx.Date.Year == today.Year && tx.Date.Month == today.Month)
            {
                if (tx.Type == SavingsTxType.Deposit)
                {
                    monthlyDeposits += tx.Amount;
                }
                else
                {
                    monthlyWithdrawals += tx.Amount;
                }
            }
        }

        var progressList = new List<SavingsGoalProgress>(goals.Count);
        decimal totalSaved = 0m;
        decimal totalGoalsTarget = 0m;
        decimal totalRemaining = 0m;
        decimal cappedProgressSum = 0m;
        int completedCount = 0;

        foreach (var goal in goals)
        {
            decimal saved = goalBalances.GetValueOrDefault(goal.Id);
            totalSaved += saved;

            decimal positiveSaved = Math.Max(0m, saved);
            decimal target = Math.Max(0m, goal.TargetAmount);
            totalGoalsTarget += target;

            decimal remaining = Math.Max(0m, target - positiveSaved);
            totalRemaining += remaining;

            decimal ratio = target > 0m ? positiveSaved / target : 0m;
            decimal clampedPercent = Math.Clamp(ratio * 100m, 0m, 100m);
            bool isCompleted = target > 0m && saved >= target;

            bool isIndefinite = goal.PeriodType == SavingsPeriodType.Indefinite ||
                                !goal.StartDate.HasValue ||
                                !goal.TargetDate.HasValue;

            int? daysRemaining = isIndefinite
                ? null
                : goal.TargetDate!.Value.DayNumber - today.DayNumber;
            int? totalPeriodDays = isIndefinite
                ? null
                : Math.Max(1, goal.TargetDate!.Value.DayNumber - goal.StartDate!.Value.DayNumber);
            bool isOverdue = !isCompleted && daysRemaining.HasValue && daysRemaining.Value < 0;

            if (isCompleted)
            {
                completedCount++;
            }

            if (target > 0m)
            {
                cappedProgressSum += Math.Min(positiveSaved, target);
            }

            progressList.Add(new SavingsGoalProgress(
                goal,
                saved,
                remaining,
                ratio,
                clampedPercent,
                daysRemaining,
                totalPeriodDays,
                isCompleted,
                isOverdue,
                isIndefinite));
        }

        decimal overallCompletion = totalGoalsTarget > 0m ? cappedProgressSum / totalGoalsTarget : 0m;

        var summary = new SavingsSummary(
            totalSaved,
            totalGoalsTarget,
            totalRemaining,
            overallCompletion,
            monthlyDeposits,
            monthlyWithdrawals,
            monthlyDeposits - monthlyWithdrawals,
            goals.Count - completedCount,
            completedCount);

        return new SavingsSnapshot(summary, progressList);
    }
}
