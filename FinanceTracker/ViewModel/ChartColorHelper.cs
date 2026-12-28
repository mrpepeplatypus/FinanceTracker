using SkiaSharp;

namespace FinanceTracker.ViewModel;

internal static class ChartColorHelper
{
    public static SKColor ParseOrDefault(string? hex, SKColor fallback) =>
        !string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex.Trim(), out var parsed)
            ? parsed
            : fallback;

    public static SKColor ParseOrDefault(string? hex, string fallbackHex) =>
        ParseOrDefault(hex, SKColor.Parse(fallbackHex));

    public static decimal SafeToDecimal(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0m;
        }

        if (value >= (double)decimal.MaxValue)
        {
            return decimal.MaxValue;
        }

        if (value <= (double)decimal.MinValue)
        {
            return decimal.MinValue;
        }

        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            return 0m;
        }
    }
}

