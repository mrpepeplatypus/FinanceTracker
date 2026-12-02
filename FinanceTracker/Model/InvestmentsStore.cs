using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace FinanceTracker.Model
{
    // Shared across fresh InvestmentsVM instances so edits survive tab switches.
    public static class InvestmentsStore
    {
        public static List<InvestmentModel> Holdings { get; } = CreateSeedHoldings();

        public static Dictionary<string, double> CategoryTargets { get; } = new()
        {
            ["ETFs"] = 40,
            ["Stocks"] = 20,
            ["Bonds"] = 20,
            ["Savings"] = 10,
            ["Crypto"] = 10,
            ["Real Estate"] = 0,
            ["Other"] = 0
        };

        public static Dictionary<string, decimal> GoalTargets { get; } = new()
        {
            ["Retirement"] = 25000m,
            ["Emergency Fund"] = 10000m,
            ["Long-Term Growth"] = 8000m
        };

        private static Brush Hex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        private static List<InvestmentModel> CreateSeedHoldings()
        {
            return new List<InvestmentModel>
            {
                new InvestmentModel
                {
                    Name = "S&P 500 Index",
                    Ticker = "VOO",
                    Category = "ETFs",
                    UseUnitTracking = true,
                    Quantity = 12m,
                    AverageBuyPrice = 420m,
                    CurrentUnitPrice = 485m,
                    DividendsReceived = 95m,
                    GoalName = "Retirement",
                    Notes = "Monthly DCA core ETF",
                    Color = Hex("#2ECC71"),
                    LastEdited = DateTime.Now.AddHours(-3)
                },
                new InvestmentModel
                {
                    Name = "Apple Inc.",
                    Ticker = "AAPL",
                    Category = "Stocks",
                    UseUnitTracking = true,
                    Quantity = 15m,
                    AverageBuyPrice = 175m,
                    CurrentUnitPrice = 212m,
                    DividendsReceived = 32m,
                    GoalName = "Retirement",
                    Notes = "Long-term tech position",
                    Color = Hex("#3498DB"),
                    LastEdited = DateTime.Now.AddDays(-1)
                },
                new InvestmentModel
                {
                    Name = "Treasury Bonds 4Y",
                    Ticker = "COI",
                    Category = "Bonds",
                    UseUnitTracking = false,
                    InvestedAmount = 3000m,
                    CurrentValue = 3210m,
                    DividendsReceived = 180m,
                    GoalName = "Emergency Fund",
                    Notes = "Inflation-indexed government bonds",
                    Color = Hex("#1ABC9C"),
                    LastEdited = DateTime.Now.AddDays(-2)
                },
                new InvestmentModel
                {
                    Name = "High-Yield Savings",
                    Ticker = "HYSA",
                    Category = "Savings",
                    UseUnitTracking = false,
                    InvestedAmount = 2500m,
                    CurrentValue = 2590m,
                    DividendsReceived = 90m,
                    GoalName = "Emergency Fund",
                    Notes = "Liquid cash reserve at 4.5% APY",
                    Color = Hex("#F1C40F"),
                    LastEdited = DateTime.Now.AddDays(-4)
                },
                new InvestmentModel
                {
                    Name = "Bitcoin",
                    Ticker = "BTC",
                    Category = "Crypto",
                    UseUnitTracking = true,
                    Quantity = 0.04m,
                    AverageBuyPrice = 62000m,
                    CurrentUnitPrice = 58500m,
                    DividendsReceived = 0m,
                    GoalName = "Long-Term Growth",
                    Notes = "Cold storage allocation",
                    Color = Hex("#E67E22"),
                    LastEdited = DateTime.Now.AddHours(-6)
                }
            };
        }
    }
}
