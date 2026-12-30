using FinanceTracker.Core.Domain;

namespace FinanceTracker.Services;

public sealed record TransactionDialogResult(
    InvestmentTransaction Transaction,
    PolishBondTermsEntry? BondTerms = null);

public sealed record PriceOverrideDialogResult(MarketPriceEntry? UpdatedPrice, bool ClearOverride);

public sealed record SavingsTransferTargetOption(int GoalId, string Label, decimal AvailableBalance);

public interface IDialogService
{
    Task<InvestmentTransaction?> ShowTransactionDialogAsync(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null,
        IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null);

    async Task<TransactionDialogResult?> ShowInvestmentTransactionDialogAsync(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null,
        IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
    {
        var tx = await ShowTransactionDialogAsync(
            existing,
            knownTickers,
            fxRates,
            heldQuantities,
            existingTransactions);

        return tx is null ? null : new TransactionDialogResult(tx, null);
    }

    Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
        string ticker,
        decimal currentPrice,
        string currency,
        bool hasExistingOverride);

    Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null);

    Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
        SavingsTxType initialType,
        IReadOnlyList<SavingsTransferTargetOption> targetOptions,
        int? preselectedGoalId = null);

    bool Confirm(string title, string message);

    bool ConfirmWithDelay(string title, string message, int delaySeconds = 5);
}
