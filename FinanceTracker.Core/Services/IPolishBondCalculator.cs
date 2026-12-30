using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public interface IPolishBondCalculator
{
    bool IsPolishTreasuryBond(string? ticker);

    bool TryParseTicker(string? ticker, out ParsedPolishBond? bond);

    PolishBondTermsEntry GetDefaultTerms(ParsedPolishBond bond, DateOnly? purchaseDate = null);

    decimal CalculateUnitValuePln(
        ParsedPolishBond bond,
        DateOnly purchaseDate,
        DateOnly valuationDate,
        PolishBondTermsEntry? customTerms = null);
}

