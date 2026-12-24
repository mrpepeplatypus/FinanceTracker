namespace FinanceTracker.Currency;

public sealed record CurrencyOption(
    AppCurrency Currency,
    string Code,
    string Symbol,
    string DisplayName);

