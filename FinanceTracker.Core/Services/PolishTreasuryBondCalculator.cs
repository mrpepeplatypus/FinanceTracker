using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class PolishTreasuryBondCalculator : IPolishBondCalculator
{
    public const decimal FaceValuePln = 100m;
    private const decimal DefaultProjectedCpiPercent = 3.50m;
    private const decimal DefaultNbpReferencePercent = 5.75m;

    // Annual GUS CPI inflation figures (%) published for prior calendar years used when bond terms are not overridden.
    private static readonly IReadOnlyDictionary<int, decimal> HistoricalGusAnnualCpiPercent = new Dictionary<int, decimal>
    {
        [2018] = 1.60m,
        [2019] = 2.30m,
        [2020] = 3.40m,
        [2021] = 5.10m,
        [2022] = 14.40m,
        [2023] = 11.40m,
        [2024] = 3.60m,
        [2025] = 3.60m
    };

    public bool IsPolishTreasuryBond(string? ticker) =>
        TryParseTicker(ticker, out _);

    public bool TryParseTicker(string? ticker, out ParsedPolishBond? bond)
    {
        bond = null;
        if (string.IsNullOrWhiteSpace(ticker))
        {
            return false;
        }

        ReadOnlySpan<char> span = ticker.AsSpan().Trim();
        if (span.Length != 7)
        {
            return false;
        }

        if (!IsAsciiDigit(span[3]) || !IsAsciiDigit(span[4]) ||
            !IsAsciiDigit(span[5]) || !IsAsciiDigit(span[6]))
        {
            return false;
        }

        int month = ((span[3] - '0') * 10) + (span[4] - '0');
        if (month is < 1 or > 12)
        {
            return false;
        }

        int twoDigitYear = ((span[5] - '0') * 10) + (span[6] - '0');
        ReadOnlySpan<char> prefix = span[..3];

        PolishBondType? type = null;
        if (prefix.Equals("EDO", StringComparison.OrdinalIgnoreCase))
        {
            type = PolishBondType.Edo;
        }
        else if (prefix.Equals("COI", StringComparison.OrdinalIgnoreCase))
        {
            type = PolishBondType.Coi;
        }
        else if (prefix.Equals("TOS", StringComparison.OrdinalIgnoreCase))
        {
            type = PolishBondType.Tos;
        }
        else if (prefix.Equals("ROR", StringComparison.OrdinalIgnoreCase))
        {
            type = PolishBondType.Ror;
        }

        if (type is null)
        {
            return false;
        }

        string normalizedTicker = span.ToString().ToUpperInvariant();
        bond = new ParsedPolishBond(normalizedTicker, type.Value, month, 2000 + twoDigitYear);
        return true;
    }

    public PolishBondTermsEntry GetDefaultTerms(ParsedPolishBond bond, DateOnly? purchaseDate = null)
    {
        ArgumentNullException.ThrowIfNull(bond);

        return bond.Type switch
        {
            PolishBondType.Edo => new PolishBondTermsEntry
            {
                Ticker = bond.Ticker,
                FirstYearRatePercent = 6.55m,
                MarginPercent = 2.00m,
                ReferenceOrCpiPercent = DefaultProjectedCpiPercent
            },
            PolishBondType.Coi => new PolishBondTermsEntry
            {
                Ticker = bond.Ticker,
                FirstYearRatePercent = 6.30m,
                MarginPercent = 1.50m,
                ReferenceOrCpiPercent = DefaultProjectedCpiPercent
            },
            PolishBondType.Tos => new PolishBondTermsEntry
            {
                Ticker = bond.Ticker,
                FirstYearRatePercent = 5.95m,
                MarginPercent = 0m,
                ReferenceOrCpiPercent = 0m
            },
            PolishBondType.Ror => new PolishBondTermsEntry
            {
                Ticker = bond.Ticker,
                FirstYearRatePercent = DefaultNbpReferencePercent,
                MarginPercent = 0m,
                ReferenceOrCpiPercent = DefaultNbpReferencePercent
            },
            _ => new PolishBondTermsEntry
            {
                Ticker = bond.Ticker,
                FirstYearRatePercent = 5.00m
            }
        };
    }

    public decimal CalculateUnitValuePln(
        ParsedPolishBond bond,
        DateOnly purchaseDate,
        DateOnly valuationDate,
        PolishBondTermsEntry? customTerms = null)
    {
        ArgumentNullException.ThrowIfNull(bond);

        if (valuationDate <= purchaseDate)
        {
            return FaceValuePln;
        }

        PolishBondTermsEntry effectiveTerms = customTerms ?? GetDefaultTerms(bond, purchaseDate);
        DateOnly maturityDate = purchaseDate.AddYears(bond.TenorYears);
        DateOnly effectiveDate = valuationDate > maturityDate ? maturityDate : valuationDate;

        return bond.Type switch
        {
            PolishBondType.Edo => CalculateCompoundedAnnualValue(bond, purchaseDate, effectiveDate, effectiveTerms, customTerms is not null, fixedAllYears: false),
            PolishBondType.Tos => CalculateCompoundedAnnualValue(bond, purchaseDate, effectiveDate, effectiveTerms, customTerms is not null, fixedAllYears: true),
            PolishBondType.Coi => CalculateAnnualPayoutValue(purchaseDate, effectiveDate, maturityDate, bond.TenorYears, effectiveTerms, customTerms is not null),
            PolishBondType.Ror => CalculateMonthlyPayoutValue(purchaseDate, effectiveDate, maturityDate, effectiveTerms),
            _ => FaceValuePln
        };
    }

    private static decimal CalculateCompoundedAnnualValue(
        ParsedPolishBond bond,
        DateOnly purchaseDate,
        DateOnly effectiveDate,
        PolishBondTermsEntry terms,
        bool hasCustomTerms,
        bool fixedAllYears)
    {
        decimal principal = FaceValuePln;

        for (int yearIndex = 0; yearIndex < bond.TenorYears; yearIndex++)
        {
            DateOnly periodStart = purchaseDate.AddYears(yearIndex);
            DateOnly periodEnd = purchaseDate.AddYears(yearIndex + 1);

            decimal ratePercent = fixedAllYears || yearIndex == 0
                ? Math.Max(0m, terms.FirstYearRatePercent)
                : ResolveCpiIndexedRatePercent(periodStart, terms, hasCustomTerms);

            decimal rate = ratePercent / 100m;

            if (effectiveDate >= periodEnd)
            {
                decimal fullYearInterest = Math.Round(principal * rate, 2, MidpointRounding.AwayFromZero);
                principal += fullYearInterest;
                continue;
            }

            if (effectiveDate > periodStart)
            {
                int elapsedDays = effectiveDate.DayNumber - periodStart.DayNumber;
                int periodDays = periodEnd.DayNumber - periodStart.DayNumber;
                decimal accrued = Math.Round(principal * rate * elapsedDays / periodDays, 2, MidpointRounding.AwayFromZero);
                return principal + accrued;
            }

            break;
        }

        return principal;
    }

    private static decimal CalculateAnnualPayoutValue(
        DateOnly purchaseDate,
        DateOnly effectiveDate,
        DateOnly maturityDate,
        int tenorYears,
        PolishBondTermsEntry terms,
        bool hasCustomTerms)
    {
        if (effectiveDate >= maturityDate)
        {
            return FaceValuePln;
        }

        for (int yearIndex = 0; yearIndex < tenorYears; yearIndex++)
        {
            DateOnly periodStart = purchaseDate.AddYears(yearIndex);
            DateOnly periodEnd = purchaseDate.AddYears(yearIndex + 1);

            if (effectiveDate >= periodEnd)
            {
                continue;
            }

            int elapsedDays = effectiveDate.DayNumber - periodStart.DayNumber;
            if (elapsedDays <= 0)
            {
                return FaceValuePln;
            }

            decimal ratePercent = yearIndex == 0
                ? Math.Max(0m, terms.FirstYearRatePercent)
                : ResolveCpiIndexedRatePercent(periodStart, terms, hasCustomTerms);

            int periodDays = periodEnd.DayNumber - periodStart.DayNumber;
            decimal accrued = Math.Round(
                FaceValuePln * (ratePercent / 100m) * elapsedDays / periodDays,
                2,
                MidpointRounding.AwayFromZero);

            return FaceValuePln + accrued;
        }

        return FaceValuePln;
    }

    private static decimal CalculateMonthlyPayoutValue(
        DateOnly purchaseDate,
        DateOnly effectiveDate,
        DateOnly maturityDate,
        PolishBondTermsEntry terms)
    {
        if (effectiveDate >= maturityDate)
        {
            return FaceValuePln;
        }

        for (int monthIndex = 0; monthIndex < 12; monthIndex++)
        {
            DateOnly periodStart = purchaseDate.AddMonths(monthIndex);
            DateOnly periodEnd = purchaseDate.AddMonths(monthIndex + 1);

            if (effectiveDate >= periodEnd)
            {
                continue;
            }

            int elapsedDays = effectiveDate.DayNumber - periodStart.DayNumber;
            if (elapsedDays <= 0)
            {
                return FaceValuePln;
            }

            decimal annualRatePercent = monthIndex == 0
                ? Math.Max(0m, terms.FirstYearRatePercent)
                : Math.Max(0m, terms.ReferenceOrCpiPercent) + Math.Max(0m, terms.MarginPercent);

            int periodDays = periodEnd.DayNumber - periodStart.DayNumber;
            decimal monthlyRate = (annualRatePercent / 100m) / 12m;
            decimal accrued = Math.Round(
                FaceValuePln * monthlyRate * elapsedDays / periodDays,
                2,
                MidpointRounding.AwayFromZero);

            return FaceValuePln + accrued;
        }

        return FaceValuePln;
    }

    private static decimal ResolveCpiIndexedRatePercent(
        DateOnly periodStart,
        PolishBondTermsEntry terms,
        bool hasCustomTerms)
    {
        decimal rawCpi = hasCustomTerms
            ? terms.ReferenceOrCpiPercent
            : HistoricalGusAnnualCpiPercent.TryGetValue(periodStart.Year - 1, out decimal historicalCpi)
                ? historicalCpi
                : terms.ReferenceOrCpiPercent;

        // Polish CPI-indexed bond prospectuses floor negative inflation at 0% before adding the margin.
        return Math.Max(0m, rawCpi) + Math.Max(0m, terms.MarginPercent);
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
}

