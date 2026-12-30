using FinanceTracker.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinanceTracker.Core.Data;

public sealed class SqliteAppDataResetService : IAppDataResetService
{
    private readonly Func<InvestmentsDbContext> _contextFactory;
    private readonly string? _legacyJsonPath;

    public event EventHandler? DataCleared;

    public SqliteAppDataResetService(
        Func<InvestmentsDbContext> contextFactory,
        string? legacyJsonPath = null)
    {
        _contextFactory = contextFactory;
        _legacyJsonPath = legacyJsonPath;
    }

    public async Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await DatabaseInitializer.InitializeAsync(db, cancellationToken);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.SavingsTransactions.ExecuteDeleteAsync(cancellationToken);
        await db.SavingsGoals.ExecuteDeleteAsync(cancellationToken);
        await db.Transactions.ExecuteDeleteAsync(cancellationToken);
        await db.MarketPriceHistory.ExecuteDeleteAsync(cancellationToken);
        await db.PolishBondTerms.ExecuteDeleteAsync(cancellationToken);
        await db.MarketPrices.ExecuteDeleteAsync(cancellationToken);
        await db.CashFlowItems.ExecuteDeleteAsync(cancellationToken);
        await db.FxRates.Where(r => r.Currency != "PLN").ExecuteDeleteAsync(cancellationToken);

        bool hasPlnRate = await db.FxRates.AnyAsync(r => r.Currency == "PLN", cancellationToken);
        if (!hasPlnRate)
        {
            db.FxRates.Add(new FxRateEntry
            {
                Currency = "PLN",
                RateToPln = 1m,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        // Remove legacy cash-flow JSON so startup migration does not re-import cleared entries.
        if (!string.IsNullOrWhiteSpace(_legacyJsonPath))
        {
            if (File.Exists(_legacyJsonPath))
            {
                File.Delete(_legacyJsonPath);
            }

            string migratedBackupPath = $"{_legacyJsonPath}.migrated.bak";
            if (File.Exists(migratedBackupPath))
            {
                File.Delete(migratedBackupPath);
            }
        }

        DataCleared?.Invoke(this, EventArgs.Empty);
    }
}

