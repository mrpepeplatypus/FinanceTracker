using System;
using System.Windows.Media;

namespace FinanceTracker.Model
{
    public class InvestmentGoalModel
    {
        public string Name { get; set; } = string.Empty;
        public decimal CurrentAmount { get; set; }
        public decimal TargetAmount { get; set; }
        public Brush? Color { get; set; }

        public double ProgressPercent => TargetAmount > 0
            ? Math.Min(100.0, (double)(CurrentAmount / TargetAmount) * 100.0)
            : 0.0;

        public decimal RemainingAmount => Math.Max(0m, TargetAmount - CurrentAmount);
    }
}
