using FinanceTracker.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinanceTracker.Core.Data;

public sealed class SqliteCashFlowRepository : ICashFlowRepository
{
    private readonly Func<InvestmentsDbContext> _contextFactory;

    public SqliteCashFlowRepository(Func<InvestmentsDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await DatabaseInitializer.InitializeAsync(db, cancellationToken);
    }

    public async Task<IReadOnlyList<CashFlowItem>> GetByMonthAsync(
        CashFlowKind kind,
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        return await db.CashFlowItems
            .AsNoTracking()
            .Where(i => i.Kind == kind && i.Year == year && i.Month == month)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CashFlowItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        return await db.CashFlowItems
            .AsNoTracking()
            .OrderBy(i => i.Year)
            .ThenBy(i => i.Month)
            .ThenBy(i => i.Kind)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task SaveMonthAsync(
        CashFlowKind kind,
        int year,
        int month,
        IReadOnlyList<CashFlowItem> items,
        CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var existing = await db.CashFlowItems
            .Where(i => i.Kind == kind && i.Year == year && i.Month == month)
            .ToListAsync(cancellationToken);

        if (existing.Count > 0)
        {
            db.CashFlowItems.RemoveRange(existing);
        }

        for (int index = 0; index < items.Count; index++)
        {
            var src = items[index];
            db.CashFlowItems.Add(new CashFlowItem
            {
                Year = year,
                Month = month,
                Kind = kind,
                Name = src.Name?.Trim() ?? string.Empty,
                Value = src.Value,
                LastEditedUtc = src.LastEditedUtc,
                ColorHex = string.IsNullOrWhiteSpace(src.ColorHex) ? null : src.ColorHex.Trim(),
                SortOrder = index
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<bool> HasAnyItemsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = _contextFactory();
        return await db.CashFlowItems.AsNoTracking().AnyAsync(cancellationToken);
    }
}

