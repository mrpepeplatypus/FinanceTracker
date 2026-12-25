namespace FinanceTracker.Core.Data;

public interface IAppDataResetService
{
    event EventHandler? DataCleared;
    Task ClearAllDataAsync(CancellationToken cancellationToken = default);
}

