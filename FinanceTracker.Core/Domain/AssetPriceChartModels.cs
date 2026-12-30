namespace FinanceTracker.Core.Domain;

public enum AssetPriceFilterMode
{
    AllStocks = 0,
    ByCountry = 1,
    BondsOnly = 2,
    AverageAll = 3
}

public enum PriceChartZoomPreset
{
    OneMonth = 0,
    ThreeMonths = 1,
    SixMonths = 2,
    OneYear = 3,
    All = 4,
    Custom = 5
}

public sealed record AssetCountryOption(
    string CountryCode,
    int AssetCount);

public sealed record AssetPriceDataPoint(
    int DateIndex,
    DateOnly Date,
    decimal PricePln);

public sealed record AssetBuyMarker(
    int TransactionId,
    string Ticker,
    int DateIndex,
    DateOnly Date,
    decimal Quantity,
    decimal BuyUnitPrice,
    string TxCurrency,
    decimal TotalCostPln,
    decimal ChartLinePricePln);

public sealed record AssetPriceSeriesModel(
    string SeriesKey,
    string Ticker,
    bool IsAverageSeries,
    string CountryCode,
    AssetClass AssetClass,
    IReadOnlyList<AssetPriceDataPoint> Points,
    IReadOnlyList<AssetBuyMarker> BuyMarkers);

public sealed record AssetPriceChartSnapshot(
    IReadOnlyList<DateOnly> TimelineDates,
    IReadOnlyList<AssetCountryOption> AvailableCountries,
    string? EffectiveCountryCode,
    IReadOnlyList<AssetPriceSeriesModel> CandidateSeries,
    IReadOnlyList<string> DefaultEnabledSeriesKeys,
    IReadOnlyList<AssetPriceSeriesModel> VisibleSeries,
    bool HasPortfolioAssets);

