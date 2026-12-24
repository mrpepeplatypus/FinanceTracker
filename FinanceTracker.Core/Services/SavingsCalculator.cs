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
        decimal totalBalance = 0m;
        decimal monthlyDeposits = 0m;
        decimal monthlyWithdrawals = 0m;

        foreach (var tx in transactions)
        {
            decimal signedAmount = tx.Type == SavingsTxType.Deposit ? tx.Amount : -tx.Amount;
            totalBalance += signedAmount;

            if (tx.GoalId.HasValue)
            {
                goalBalances[tx.GoalId.Value] = goalBalances.GetValueOrDefault(tx.GoalId.Value) + signedAmount;
            }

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
        decimal allocatedToGoals = 0m;
        decimal totalGoalsTarget = 0m;
        decimal cappedProgressSum = 0m;
        int completedCount = 0;

        foreach (var goal in goals)
        {
            decimal saved = goalBalances.GetValueOrDefault(goal.Id);
            allocatedToGoals += saved;

            decimal positiveSaved = Math.Max(0m, saved);
            decimal target = Math.Max(0m, goal.TargetAmount);
            totalGoalsTarget += target;

            decimal remaining = Math.Max(0m, target - positiveSaved);
            decimal ratio = target > 0m ? positiveSaved / target : 0m;
            decimal clampedPercent = Math.Clamp(ratio * 100m, 0m, 100m);
            bool isCompleted = target > 0m && saved >= target;

            int daysRemaining = goal.TargetDate.DayNumber - today.DayNumber;
            int totalPeriodDays = Math.Max(1, goal.TargetDate.DayNumber - goal.StartDate.DayNumber);
            bool isOverdue = !isCompleted && daysRemaining < 0;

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
                isOverdue));
        }

        decimal unallocated = totalBalance - allocatedToGoals;
        decimal overallCompletion = totalGoalsTarget > 0m ? cappedProgressSum / totalGoalsTarget : 0m;

        var summary = new SavingsSummary(
            totalBalance,
            allocatedToGoals,
            unallocated,
            totalGoalsTarget,
            overallCompletion,
            monthlyDeposits,
            monthlyWithdrawals,
            monthlyDeposits - monthlyWithdrawals,
            goals.Count - completedCount,
            completedCount);

        return new SavingsSnapshot(summary, progressList);
    }
}

