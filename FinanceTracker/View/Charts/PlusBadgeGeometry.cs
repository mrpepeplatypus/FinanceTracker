using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView.Drawing;
using LiveChartsCore.SkiaSharpView.Drawing.Geometries;
using SkiaSharp;

namespace FinanceTracker.View.Charts;

public sealed class BuyMarkerChartPoint : ObservablePoint
{
    public int TransactionId { get; }
    public string Ticker { get; }
    public DateOnly Date { get; }
    public decimal Quantity { get; }
    public decimal BuyUnitPrice { get; }
    public string TxCurrency { get; }
    public decimal TotalCostPln { get; }
    public int BuyCountOnDate { get; }
    public string TooltipText { get; }

    public BuyMarkerChartPoint(
        int dateIndex,
        double chartLinePricePln,
        int transactionId,
        string ticker,
        DateOnly date,
        decimal quantity,
        decimal buyUnitPrice,
        string txCurrency,
        decimal totalCostPln,
        int buyCountOnDate,
        string tooltipText)
        : base(dateIndex, chartLinePricePln)
    {
        TransactionId = transactionId;
        Ticker = ticker;
        Date = date;
        Quantity = quantity;
        BuyUnitPrice = buyUnitPrice;
        TxCurrency = txCurrency;
        TotalCostPln = totalCostPln;
        BuyCountOnDate = buyCountOnDate;
        TooltipText = tooltipText;
    }
}

public sealed class PlusBadgeGeometry : CircleGeometry
{
    public override void Draw(SkiaSharpDrawingContext context)
    {
        base.Draw(context);

        SKPaint paint = context.ActiveSkiaPaint;
        if (paint.Style == SKPaintStyle.Fill)
        {
            return;
        }

        float radius = Math.Min(Width, Height) * 0.5f;
        if (radius <= 0f)
        {
            return;
        }

        float cx = X + (Width * 0.5f);
        float cy = Y + (Height * 0.5f);
        float arm = radius * 0.52f;
        context.Canvas.DrawLine(cx - arm, cy, cx + arm, cy, paint);
        context.Canvas.DrawLine(cx, cy - arm, cx, cy + arm, paint);
    }
}

