using FinanceTracker.Core.Domain;

namespace FinanceTracker.Services;

public sealed record PriceOverrideDialogResult(MarketPriceEntry? UpdatedPrice, bool ClearOverride);

public interface IDialogService
{
    Task<InvestmentTransaction?> ShowTransactionDialogAsync(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null);

    Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
        string ticker,
        decimal currentPrice,
        string currency,
        bool hasExistingOverride);

    bool Confirm(string title, string message);
}
