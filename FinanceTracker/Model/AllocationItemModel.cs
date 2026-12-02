using System.Windows.Media;

namespace FinanceTracker.Model
{
    public class AllocationItemModel
    {
        public string Name { get; set; } = string.Empty;
        public Brush? Color { get; set; }
        public decimal CurrentValue { get; set; }
        public double ActualPercent { get; set; }
        public double? TargetPercent { get; set; }

        public bool HasTarget => TargetPercent.HasValue;

        public double VariancePercent => TargetPercent.HasValue ? ActualPercent - TargetPercent.Value : 0;

        public bool IsOverweight => TargetPercent.HasValue && VariancePercent > 2.0;

        public bool IsUnderweight => TargetPercent.HasValue && VariancePercent < -2.0;

        public string TargetSummary => TargetPercent.HasValue
            ? $"Target {TargetPercent.Value:0}%"
            : string.Empty;

        public string VarianceText
        {
            get
            {
                if (!TargetPercent.HasValue)
                {
                    return string.Empty;
                }

                if (VariancePercent > 2.0)
                {
                    return $"+{VariancePercent:0.0}% over";
                }

                if (VariancePercent < -2.0)
                {
                    return $"{VariancePercent:0.0}% under";
                }

                return "On target";
            }
        }
    }
}
