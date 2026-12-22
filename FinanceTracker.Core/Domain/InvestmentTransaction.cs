namespace FinanceTracker.Core.Domain;

public sealed class InvestmentTransaction
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public InvestmentTxType Type { get; set; }
    public string Ticker { get; set; } = string.Empty;
    public AssetClass AssetClass { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string Currency { get; set; } = "PLN";
    public decimal ExchangeRateToPln { get; set; } = 1m;
    public decimal Fee { get; set; }
    public decimal Tax { get; set; }
    public string Notes { get; set; } = string.Empty;

    public decimal GrossAmountInCurrency =>
        Type is InvestmentTxType.Buy or InvestmentTxType.Sell
            ? Quantity * UnitPrice
            : (Quantity > 0m ? Quantity * UnitPrice : UnitPrice);

    public decimal TotalPln => Type switch
    {
        InvestmentTxType.Buy => (GrossAmountInCurrency + Fee) * ExchangeRateToPln,
        InvestmentTxType.Sell => (GrossAmountInCurrency - Fee - Tax) * ExchangeRateToPln,
        InvestmentTxType.Dividend or InvestmentTxType.Interest => (GrossAmountInCurrency - Fee - Tax) * ExchangeRateToPln,
        InvestmentTxType.Deposit => (GrossAmountInCurrency - Fee) * ExchangeRateToPln,
        InvestmentTxType.Withdrawal => (GrossAmountInCurrency + Fee) * ExchangeRateToPln,
        _ => GrossAmountInCurrency * ExchangeRateToPln
    };
}

