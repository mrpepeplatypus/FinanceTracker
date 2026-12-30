using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public static class AssetCountryResolver
{
    public const string GlobalCountryCode = "GLOBAL";

    public static string ResolveCountryCode(
        string? ticker,
        AssetClass assetClass,
        string? currency,
        IPolishBondCalculator? bondCalculator = null)
    {
        string normalizedTicker = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedTicker))
        {
            return GlobalCountryCode;
        }

        if (bondCalculator is not null && bondCalculator.IsPolishTreasuryBond(normalizedTicker))
        {
            return "PL";
        }

        int dotIndex = normalizedTicker.LastIndexOf('.');
        if (dotIndex > 0 && dotIndex < normalizedTicker.Length - 1)
        {
            string suffix = normalizedTicker[(dotIndex + 1)..];
            string? mappedBySuffix = MapExchangeSuffix(suffix);
            if (mappedBySuffix is not null)
            {
                return mappedBySuffix;
            }
        }

        if (assetClass == AssetClass.Crypto)
        {
            return GlobalCountryCode;
        }

        string normalizedCurrency = currency?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalizedCurrency switch
        {
            "PLN" => "PL",
            "USD" => "US",
            "GBP" => "UK",
            "CHF" => "CH",
            "CAD" => "CA",
            "JPY" => "JP",
            "AUD" => "AU",
            "EUR" => "EU",
            _ => GlobalCountryCode
        };
    }

    private static string? MapExchangeSuffix(string suffix) => suffix switch
    {
        "WA" => "PL",
        "DE" or "F" or "BE" or "MU" or "DU" or "HM" or "HA" or "SG" => "DE",
        "L" or "IL" => "UK",
        "US" or "NY" or "OQ" => "US",
        "PA" => "FR",
        "AS" => "NL",
        "SW" or "VX" => "CH",
        "MI" => "IT",
        "MC" => "ES",
        "TO" or "V" or "NE" => "CA",
        "T" => "JP",
        "AX" => "AU",
        "HK" => "HK",
        "ST" => "SE",
        "OL" => "NO",
        "CO" => "DK",
        "HE" => "FI",
        "VI" => "AT",
        "BR" => "BE",
        "LS" => "PT",
        _ => null
    };
}

