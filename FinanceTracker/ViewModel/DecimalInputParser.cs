using System.Globalization;

namespace FinanceTracker.ViewModel;

public static class DecimalInputParser
{
    public static bool TryParse(string? input, out decimal value, bool emptyAsZero = false)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            value = 0m;
            return emptyAsZero;
        }

        string cleaned = input.Trim()
            .Replace(" ", string.Empty)
            .Replace("\u00A0", string.Empty);

        int lastComma = cleaned.LastIndexOf(',');
        int lastDot = cleaned.LastIndexOf('.');

        if (lastComma >= 0 && lastDot >= 0)
        {
            cleaned = lastComma > lastDot
                ? cleaned.Replace(".", string.Empty).Replace(',', '.')
                : cleaned.Replace(",", string.Empty);
        }
        else if (lastComma >= 0)
        {
            int commaCount = cleaned.Count(c => c == ',');
            cleaned = commaCount == 1
                ? cleaned.Replace(',', '.')
                : cleaned.Replace(",", string.Empty);
        }

        return decimal.TryParse(
            cleaned,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);
    }

    public static string FormatEditable(decimal value, string format = "0.########") =>
        value.ToString(format, CultureInfo.InvariantCulture);
}

