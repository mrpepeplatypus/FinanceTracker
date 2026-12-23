using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Data;

public interface ICashFlowRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashFlowItem>> GetByMonthAsync(CashFlowKind kind, int year, int month, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashFlowItem>> GetAllAsync(CancellationToken cancellationToken = default);
    Task SaveMonthAsync(CashFlowKind kind, int year, int month, IReadOnlyList<CashFlowItem> items, CancellationToken cancellationToken = default);
    Task<bool> HasAnyItemsAsync(CancellationToken cancellationToken = default);
}

