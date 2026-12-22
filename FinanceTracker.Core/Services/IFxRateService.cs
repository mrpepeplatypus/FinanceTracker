namespace FinanceTracker.Core.Services;

public interface IFxRateService
{
    Task<IReadOnlyDictionary<string, decimal>> GetLatestRatesToPlnAsync(CancellationToken cancellationToken = default);
    Task<decimal?> GetRateToPlnAsync(string currency, DateOnly date, CancellationToken cancellationToken = default);
}

