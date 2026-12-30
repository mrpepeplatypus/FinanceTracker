using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Services;

public sealed class OverviewAnalyticsService : IOverviewAnalyticsService
{
    private const string DefaultIncomeColor = "#4CAF50";
    private const string DefaultSpendingColor = "#EF5350";
    private const int MaxHistoryMonths = 60;

    private readonly IPortfolioCalculator _portfolioCalculator;
    private readonly ISavingsCalculator _savingsCalculator;

    public OverviewAnalyticsService(
        IPortfolioCalculator portfolioCalculator,
        ISavingsCalculator? savingsCalculator = null)
    {
        _portfolioCalculator = portfolioCalculator;
        _savingsCalculator = savingsCalculator ?? new SavingsCalculator();
    }

    public OverviewSnapshot BuildSnapshot(
        IReadOnlyCollection<CashFlowItem> cashFlowItems,
        IReadOnlyCollection<InvestmentTransaction> investmentTransactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        OverviewPeriod period,
        int chartYear,
        DateOnly today,
        IReadOnlyCollection<SavingsGoal>? savingsGoals = null,
        IReadOnlyCollection<SavingsTransaction>? savingsTransactions = null,
        DateOnly? selectedMonth = null,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory = null,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms = null)
    {
        (DateOnly? periodStart, DateOnly? periodEnd) = ResolvePeriodBounds(period, today, selectedMonth);
        int normalizedChartYear = Math.Clamp(chartYear, 1, 9999);

        var validCashFlow = cashFlowItems
            .Where(i => i.Year is >= 1 and <= 9999 && i.Month is >= 1 and <= 12)
            .ToList();

        var periodCashFlow = FilterCashFlowByPeriod(validCashFlow, periodStart, periodEnd);

        decimal totalIncomePln = 0m;
        decimal totalSpendingPln = 0m;
        var activeMonths = new HashSet<(int Year, int Month)>();

        foreach (var item in periodCashFlow)
        {
            if (item.Kind == CashFlowKind.Income)
            {
                totalIncomePln += item.Value;
            }
            else if (item.Kind == CashFlowKind.Spending)
            {
                totalSpendingPln += item.Value;
            }

            if (item.Value > 0m)
            {
                activeMonths.Add((item.Year, item.Month));
            }
        }

        decimal netBalancePln = totalIncomePln - totalSpendingPln;
        bool hasIncomeForSavingsRate = totalIncomePln > 0m;
        decimal savingsRatePercent = hasIncomeForSavingsRate
            ? netBalancePln / totalIncomePln
            : 0m;

        var yearlyBars = BuildYearlyMonthlyBars(validCashFlow, normalizedChartYear);
        decimal chartYearIncome = yearlyBars.Sum(b => b.IncomePln);
        decimal chartYearSpending = yearlyBars.Sum(b => b.SpendingPln);

        var topSpendings = BuildCategoryRanking(periodCashFlow, CashFlowKind.Spending, DefaultSpendingColor);
        var topIncomes = BuildCategoryRanking(periodCashFlow, CashFlowKind.Income, DefaultIncomeColor);

        var investments = BuildInvestmentGrowth(
            investmentTransactions,
            currentPrices,
            currentFxRates,
            period,
            periodStart,
            periodEnd,
            today,
            priceHistory,
            bondTerms);

        var savings = BuildSavingsSummary(
            savingsGoals,
            savingsTransactions,
            periodStart,
            periodEnd,
            today);

        return new OverviewSnapshot(
            period,
            periodStart,
            periodEnd,
            normalizedChartYear,
            totalIncomePln,
            totalSpendingPln,
            netBalancePln,
            savingsRatePercent,
            hasIncomeForSavingsRate,
            activeMonths.Count,
            yearlyBars,
            chartYearIncome,
            chartYearSpending,
            topSpendings,
            topIncomes,
            investments,
            savings);
    }

    public static (DateOnly? Start, DateOnly? End) ResolvePeriodBounds(
        OverviewPeriod period,
        DateOnly today,
        DateOnly? selectedMonth = null)
    {
        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var currentMonthEnd = EndOfMonth(today.Year, today.Month);

        if (period == OverviewPeriod.Month && selectedMonth.HasValue)
        {
            var anchor = selectedMonth.Value;
            return (new DateOnly(anchor.Year, anchor.Month, 1), EndOfMonth(anchor.Year, anchor.Month));
        }

        return period switch
        {
            OverviewPeriod.Month => (currentMonthStart, currentMonthEnd),
            OverviewPeriod.SixMonths => (currentMonthStart.AddMonths(-5), currentMonthEnd),
            OverviewPeriod.YearToDate => (new DateOnly(today.Year, 1, 1), currentMonthEnd),
            OverviewPeriod.OneYear => (currentMonthStart.AddMonths(-11), currentMonthEnd),
            OverviewPeriod.AllTime => (null, null),
            _ => (currentMonthStart, currentMonthEnd)
        };
    }

    private static List<CashFlowItem> FilterCashFlowByPeriod(
        List<CashFlowItem> items,
        DateOnly? periodStart,
        DateOnly? periodEnd)
    {
        if (periodStart is null || periodEnd is null)
        {
            return items;
        }

        var startMonth = new DateOnly(periodStart.Value.Year, periodStart.Value.Month, 1);
        var endMonth = new DateOnly(periodEnd.Value.Year, periodEnd.Value.Month, 1);

        var filtered = new List<CashFlowItem>();
        foreach (var item in items)
        {
            var itemMonth = new DateOnly(item.Year, item.Month, 1);
            if (itemMonth >= startMonth && itemMonth <= endMonth)
            {
                filtered.Add(item);
            }
        }

        return filtered;
    }

    private static IReadOnlyList<MonthlyCashFlowBar> BuildYearlyMonthlyBars(
        List<CashFlowItem> items,
        int chartYear)
    {
        var incomes = new decimal[12];
        var spendings = new decimal[12];

        foreach (var item in items)
        {
            if (item.Year != chartYear)
            {
                continue;
            }

            int idx = item.Month - 1;
            if (item.Kind == CashFlowKind.Income)
            {
                incomes[idx] += item.Value;
            }
            else if (item.Kind == CashFlowKind.Spending)
            {
                spendings[idx] += item.Value;
            }
        }

        var bars = new MonthlyCashFlowBar[12];
        for (int i = 0; i < 12; i++)
        {
            bars[i] = new MonthlyCashFlowBar(chartYear, i + 1, incomes[i], spendings[i]);
        }

        return bars;
    }

    private static IReadOnlyList<CategoryRankingItem> BuildCategoryRanking(
        List<CashFlowItem> periodItems,
        CashFlowKind kind,
        string fallbackColor)
    {
        var grouped = periodItems
            .Where(i => i.Kind == kind && i.Value > 0m)
            .GroupBy(i => i.Name?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var latest = g
                    .OrderByDescending(x => x.Year)
                    .ThenByDescending(x => x.Month)
                    .ThenByDescending(x => x.SortOrder)
                    .ThenByDescending(x => x.Id)
                    .First();

                string color = g
                    .OrderByDescending(x => x.Year)
                    .ThenByDescending(x => x.Month)
                    .Select(x => x.ColorHex)
                    .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))
                    ?.Trim() ?? fallbackColor;

                return (
                    Name: latest.Name?.Trim() ?? string.Empty,
                    TotalPln: g.Sum(x => x.Value),
                    ColorHex: color);
            })
            .OrderByDescending(x => x.TotalPln)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (grouped.Count == 0)
        {
            return Array.Empty<CategoryRankingItem>();
        }

        decimal totalForKind = grouped.Sum(x => x.TotalPln);
        decimal maxTotal = grouped[0].TotalPln;

        var ranking = new List<CategoryRankingItem>(grouped.Count);
        for (int i = 0; i < grouped.Count; i++)
        {
            var entry = grouped[i];
            decimal share = totalForKind > 0m ? entry.TotalPln / totalForKind : 0m;
            double barRatio = maxTotal > 0m ? (double)(entry.TotalPln / maxTotal) : 0.0;
            ranking.Add(new CategoryRankingItem(
                i + 1,
                entry.Name,
                entry.TotalPln,
                share,
                entry.ColorHex,
                barRatio));
        }

        return ranking;
    }

    private InvestmentGrowthSummary BuildInvestmentGrowth(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        IReadOnlyDictionary<string, MarketPriceEntry> currentPrices,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        OverviewPeriod period,
        DateOnly? periodStart,
        DateOnly? periodEnd,
        DateOnly today,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        if (transactions.Count == 0)
        {
            return new InvestmentGrowthSummary(
                0m, 0m, 0m, 0m, 0m, 0m, 0m,
                HasWalletGrowthPercent: false,
                0m, 0m, 0m, 0m, 0m, 0m, 0,
                HasInvestments: false,
                HistoryPoints: Array.Empty<WalletHistoryPoint>());
        }

        DateOnly latestOverallTxDate = transactions.Max(t => t.Date);
        DateOnly currentValuationDate = latestOverallTxDate > today ? latestOverallTxDate : today;
        var currentSnapshot = _portfolioCalculator.Calculate(
            transactions,
            currentPrices,
            currentFxRates,
            bondTerms,
            currentValuationDate);
        PortfolioSummary current = currentSnapshot.Summary;

        if (period == OverviewPeriod.AllTime || periodStart is null || periodEnd is null)
        {
            // Effective capital matches NetDepositedCapital when cash is non-negative and absorbs direct un-deposited buys when cash is negative.
            decimal allTimeContributions = current.TotalPortfolioValuePln - current.TotalProfitLossPln;
            var allTimeHistory = BuildAllTimeHistory(
                transactions,
                current.TotalPortfolioValuePln,
                today,
                priceHistory,
                currentFxRates,
                bondTerms);

            return new InvestmentGrowthSummary(
                CurrentPortfolioValuePln: current.TotalPortfolioValuePln,
                HoldingsMarketValuePln: current.HoldingsMarketValuePln,
                AvailableCashPln: current.AvailableCashPln,
                StartValuePln: 0m,
                EndValuePln: current.TotalPortfolioValuePln,
                WalletGrowthPln: current.TotalPortfolioValuePln,
                WalletGrowthPercent: 0m,
                HasWalletGrowthPercent: false,
                PeriodProfitLossPln: current.TotalProfitLossPln,
                PeriodReturnPercent: current.TotalProfitLossPercent,
                TotalProfitLossPln: current.TotalProfitLossPln,
                TotalProfitLossPercent: current.TotalProfitLossPercent,
                PeriodNetContributionsPln: allTimeContributions,
                PeriodDividendsAndInterestPln: current.TotalDividendsAndInterestPln,
                PeriodTransactionCount: transactions.Count,
                HasInvestments: true,
                HistoryPoints: allTimeHistory);
        }

        var beforePeriodTxs = transactions.Where(t => t.Date < periodStart.Value).ToList();
        var upToPeriodEndTxs = transactions.Where(t => t.Date <= periodEnd.Value).ToList();
        int periodTxCount = transactions.Count(t => t.Date >= periodStart.Value && t.Date <= periodEnd.Value);

        bool useCurrentMarketPrices = periodEnd.Value >= new DateOnly(today.Year, today.Month, 1);
        DateOnly startCutoff = periodStart.Value.AddDays(-1);
        var startSummary = beforePeriodTxs.Count > 0
            ? _portfolioCalculator.CalculateHistoricalSnapshot(
                beforePeriodTxs,
                startCutoff,
                priceHistory,
                currentFxRates,
                bondTerms).Summary
            : ZeroSummary();

        PortfolioSummary endSummary;
        if (upToPeriodEndTxs.Count == 0)
        {
            endSummary = ZeroSummary();
        }
        else if (useCurrentMarketPrices)
        {
            DateOnly latestUpToEnd = upToPeriodEndTxs.Max(t => t.Date);
            DateOnly endValuationDate = latestUpToEnd > today ? latestUpToEnd : today;
            endSummary = _portfolioCalculator.Calculate(
                upToPeriodEndTxs,
                currentPrices,
                currentFxRates,
                bondTerms,
                endValuationDate).Summary;
        }
        else
        {
            endSummary = _portfolioCalculator.CalculateHistoricalSnapshot(
                upToPeriodEndTxs,
                periodEnd.Value,
                priceHistory,
                currentFxRates,
                bondTerms).Summary;
        }

        decimal startValuePln = startSummary.TotalPortfolioValuePln;
        decimal endValuePln = endSummary.TotalPortfolioValuePln;
        decimal walletGrowthPln = endValuePln - startValuePln;

        decimal periodProfitLossPln = endSummary.TotalProfitLossPln - startSummary.TotalProfitLossPln;
        decimal startEffectiveCapital = startSummary.TotalPortfolioValuePln - startSummary.TotalProfitLossPln;
        decimal endEffectiveCapital = endSummary.TotalPortfolioValuePln - endSummary.TotalProfitLossPln;
        decimal periodNetContributionsPln = endEffectiveCapital - startEffectiveCapital;
        decimal periodDividendsPln = endSummary.TotalDividendsAndInterestPln - startSummary.TotalDividendsAndInterestPln;

        bool hasWalletGrowthPercent = startValuePln > 0m;
        decimal walletGrowthPercent = hasWalletGrowthPercent
            ? walletGrowthPln / startValuePln
            : 0m;

        decimal capitalAtRisk = startValuePln + Math.Max(0m, periodNetContributionsPln);
        decimal periodReturnPercent = capitalAtRisk > 0m
            ? periodProfitLossPln / capitalAtRisk
            : 0m;

        var historyPoints = BuildBoundedPeriodHistory(
            transactions,
            periodStart.Value,
            periodEnd.Value,
            startValuePln,
            endValuePln,
            useCurrentMarketPrices,
            today,
            priceHistory,
            currentFxRates,
            bondTerms);

        return new InvestmentGrowthSummary(
            CurrentPortfolioValuePln: current.TotalPortfolioValuePln,
            HoldingsMarketValuePln: current.HoldingsMarketValuePln,
            AvailableCashPln: current.AvailableCashPln,
            StartValuePln: startValuePln,
            EndValuePln: endValuePln,
            WalletGrowthPln: walletGrowthPln,
            WalletGrowthPercent: walletGrowthPercent,
            HasWalletGrowthPercent: hasWalletGrowthPercent,
            PeriodProfitLossPln: periodProfitLossPln,
            PeriodReturnPercent: periodReturnPercent,
            TotalProfitLossPln: current.TotalProfitLossPln,
            TotalProfitLossPercent: current.TotalProfitLossPercent,
            PeriodNetContributionsPln: periodNetContributionsPln,
            PeriodDividendsAndInterestPln: periodDividendsPln,
            PeriodTransactionCount: periodTxCount,
            HasInvestments: true,
            HistoryPoints: historyPoints);
    }

    private IReadOnlyList<WalletHistoryPoint> BuildBoundedPeriodHistory(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        DateOnly periodStart,
        DateOnly periodEnd,
        decimal startValuePln,
        decimal endValuePln,
        bool useCurrentMarketPrices,
        DateOnly today,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        var startMonth = new DateOnly(periodStart.Year, periodStart.Month, 1);
        var endMonth = new DateOnly(periodEnd.Year, periodEnd.Month, 1);

        if (startMonth == endMonth)
        {
            return BuildSingleMonthHistory(
                transactions,
                periodStart,
                periodEnd,
                startValuePln,
                endValuePln,
                today,
                priceHistory,
                currentFxRates,
                bondTerms);
        }

        var months = EnumerateMonths(startMonth, endMonth);
        var checkpointDates = new List<DateOnly>(months.Count - 1);
        for (int i = 0; i < months.Count - 1; i++)
        {
            checkpointDates.Add(EndOfMonth(months[i].Year, months[i].Month));
        }

        var checkpointValues = _portfolioCalculator.CalculateHistoricalValuesPln(
            transactions,
            checkpointDates,
            priceHistory,
            currentFxRates,
            bondTerms);
        var points = new List<WalletHistoryPoint>(months.Count);

        for (int i = 0; i < checkpointDates.Count; i++)
        {
            points.Add(new WalletHistoryPoint(
                checkpointDates[i],
                checkpointValues[i],
                IsPeriodStartMarker: false,
                IsCurrentMarketSnapshot: false));
        }

        DateOnly lastMonthStart = months[^1];
        DateOnly endMarkerDate = today >= lastMonthStart && today <= periodEnd
            ? today
            : periodEnd;
        var latestInLastMonth = transactions
            .Where(t => t.Date >= lastMonthStart && t.Date <= periodEnd)
            .Select(t => (DateOnly?)t.Date)
            .Max();
        if (latestInLastMonth.HasValue && latestInLastMonth.Value > endMarkerDate)
        {
            endMarkerDate = latestInLastMonth.Value;
        }

        points.Add(new WalletHistoryPoint(
            endMarkerDate,
            endValuePln,
            IsPeriodStartMarker: false,
            IsCurrentMarketSnapshot: useCurrentMarketPrices));

        return points;
    }

    private IReadOnlyList<WalletHistoryPoint> BuildSingleMonthHistory(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        DateOnly periodStart,
        DateOnly periodEnd,
        decimal startValuePln,
        decimal endValuePln,
        DateOnly today,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        var points = new List<WalletHistoryPoint>
        {
            new(periodStart, startValuePln, IsPeriodStartMarker: true, IsCurrentMarketSnapshot: false)
        };

        bool isCurrentMonth = periodStart.Year == today.Year && periodStart.Month == today.Month;
        DateOnly endMarkerDate = isCurrentMonth && today >= periodStart && today <= periodEnd
            ? today
            : periodEnd;
        var latestInPeriodTxDate = transactions
            .Where(t => t.Date >= periodStart && t.Date <= periodEnd)
            .Select(t => (DateOnly?)t.Date)
            .Max();
        if (latestInPeriodTxDate.HasValue && latestInPeriodTxDate.Value > endMarkerDate)
        {
            endMarkerDate = latestInPeriodTxDate.Value;
        }

        var checkpointDateSet = new SortedSet<DateOnly>();
        foreach (var tx in transactions)
        {
            if (tx.Date >= periodStart && tx.Date < endMarkerDate)
            {
                checkpointDateSet.Add(tx.Date);
            }
        }

        if (priceHistory is not null && priceHistory.Count > 0)
        {
            var activeTickers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tx in transactions)
            {
                if (tx.Date <= endMarkerDate && !string.IsNullOrWhiteSpace(tx.Ticker))
                {
                    activeTickers.Add(tx.Ticker.Trim());
                }
            }

            if (activeTickers.Count > 0)
            {
                foreach (var entry in priceHistory)
                {
                    if (entry.PriceDate > periodStart &&
                        entry.PriceDate < endMarkerDate &&
                        !string.IsNullOrWhiteSpace(entry.Ticker) &&
                        activeTickers.Contains(entry.Ticker.Trim()))
                    {
                        checkpointDateSet.Add(entry.PriceDate);
                    }
                }
            }
        }

        if (checkpointDateSet.Count > 0)
        {
            var checkpointDatesInMonth = checkpointDateSet.ToList();
            var checkpointValues = _portfolioCalculator.CalculateHistoricalValuesPln(
                transactions,
                checkpointDatesInMonth,
                priceHistory,
                currentFxRates,
                bondTerms);

            for (int i = 0; i < checkpointDatesInMonth.Count; i++)
            {
                points.Add(new WalletHistoryPoint(
                    checkpointDatesInMonth[i],
                    checkpointValues[i],
                    IsPeriodStartMarker: false,
                    IsCurrentMarketSnapshot: false));
            }
        }

        points.Add(new WalletHistoryPoint(
            endMarkerDate,
            endValuePln,
            IsPeriodStartMarker: false,
            IsCurrentMarketSnapshot: isCurrentMonth));

        return points;
    }

    private IReadOnlyList<WalletHistoryPoint> BuildAllTimeHistory(
        IReadOnlyCollection<InvestmentTransaction> transactions,
        decimal finalValue,
        DateOnly today,
        IReadOnlyCollection<MarketPriceHistoryEntry>? priceHistory,
        IReadOnlyDictionary<string, decimal> currentFxRates,
        IReadOnlyDictionary<string, PolishBondTermsEntry>? bondTerms)
    {
        DateOnly earliestTxDate = transactions.Min(t => t.Date);
        DateOnly latestTxDate = transactions.Max(t => t.Date);

        var startMonth = new DateOnly(earliestTxDate.Year, earliestTxDate.Month, 1);
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var latestTxMonth = new DateOnly(latestTxDate.Year, latestTxDate.Month, 1);
        var endMonth = latestTxMonth > currentMonth ? latestTxMonth : currentMonth;

        var months = EnumerateMonths(startMonth, endMonth);

        if (months.Count == 1)
        {
            DateOnly monthEnd = EndOfMonth(endMonth.Year, endMonth.Month);
            return BuildSingleMonthHistory(
                transactions,
                startMonth,
                monthEnd,
                startValuePln: 0m,
                endValuePln: finalValue,
                today: latestTxDate > today ? latestTxDate : today,
                priceHistory,
                currentFxRates,
                bondTerms);
        }

        // Downsample multi-year spans to keep rendering responsive while preserving first and final endpoints.
        var sampledMonths = DownsampleMonths(months, MaxHistoryMonths);
        var checkpointDates = new List<DateOnly>(sampledMonths.Count - 1);
        for (int i = 0; i < sampledMonths.Count - 1; i++)
        {
            checkpointDates.Add(EndOfMonth(sampledMonths[i].Year, sampledMonths[i].Month));
        }

        var checkpointValues = _portfolioCalculator.CalculateHistoricalValuesPln(
            transactions,
            checkpointDates,
            priceHistory,
            currentFxRates,
            bondTerms);
        var points = new List<WalletHistoryPoint>(sampledMonths.Count);

        for (int i = 0; i < checkpointDates.Count; i++)
        {
            points.Add(new WalletHistoryPoint(
                checkpointDates[i],
                checkpointValues[i],
                IsPeriodStartMarker: false,
                IsCurrentMarketSnapshot: false));
        }

        DateOnly finalDate = latestTxDate > today ? latestTxDate : today;
        points.Add(new WalletHistoryPoint(
            finalDate,
            finalValue,
            IsPeriodStartMarker: false,
            IsCurrentMarketSnapshot: true));

        return points;
    }

    private static List<DateOnly> EnumerateMonths(DateOnly startMonth, DateOnly endMonth)
    {
        var months = new List<DateOnly>();
        var cursor = startMonth;
        while (cursor <= endMonth)
        {
            months.Add(cursor);
            if (cursor.Year == 9999 && cursor.Month == 12)
            {
                break;
            }

            cursor = cursor.AddMonths(1);
        }

        return months;
    }

    private static List<DateOnly> DownsampleMonths(List<DateOnly> months, int maxCount)
    {
        if (months.Count <= maxCount)
        {
            return months;
        }

        int step = (int)Math.Ceiling((double)(months.Count - 1) / (maxCount - 1));
        var sampled = new List<DateOnly>(maxCount);
        for (int i = 0; i < months.Count - 1; i += step)
        {
            sampled.Add(months[i]);
        }

        sampled.Add(months[^1]);
        return sampled;
    }

    private SavingsOverviewSummary BuildSavingsSummary(
        IReadOnlyCollection<SavingsGoal>? savingsGoals,
        IReadOnlyCollection<SavingsTransaction>? savingsTransactions,
        DateOnly? periodStart,
        DateOnly? periodEnd,
        DateOnly today)
    {
        var goals = savingsGoals?.ToList() ?? new List<SavingsGoal>();
        var transactions = savingsTransactions?.ToList() ?? new List<SavingsTransaction>();

        if (goals.Count == 0)
        {
            return new SavingsOverviewSummary(
                0m, 0m, 0m, 0m, 0m, 0m, 0m, 0, 0,
                HasGoals: false,
                Goals: Array.Empty<SavingsGoalOverviewItem>());
        }

        var snapshot = _savingsCalculator.Calculate(goals, transactions, today);
        var summary = snapshot.Summary;

        decimal periodDeposits = 0m;
        decimal periodWithdrawals = 0m;
        foreach (var tx in transactions)
        {
            bool inPeriod = periodStart is null || periodEnd is null ||
                            (tx.Date >= periodStart.Value && tx.Date <= periodEnd.Value);
            if (!inPeriod)
            {
                continue;
            }

            if (tx.Type == SavingsTxType.Deposit)
            {
                periodDeposits += tx.Amount;
            }
            else
            {
                periodWithdrawals += tx.Amount;
            }
        }

        var items = snapshot.GoalProgress
            .Select(p => new SavingsGoalOverviewItem(
                p.Goal.Id,
                p.Goal.Name,
                p.SavedAmount,
                p.Goal.TargetAmount,
                p.CompletionRatio,
                (double)p.ClampedProgressPercent,
                p.Goal.ColorHex,
                p.Goal.PeriodType,
                p.IsCompleted,
                p.IsOverdue,
                p.IsIndefinite))
            .ToList();

        return new SavingsOverviewSummary(
            summary.TotalSavedPln,
            summary.TotalGoalsTargetPln,
            summary.TotalRemainingPln,
            summary.OverallCompletionRatio,
            periodDeposits,
            periodWithdrawals,
            periodDeposits - periodWithdrawals,
            summary.ActiveGoalsCount,
            summary.CompletedGoalsCount,
            HasGoals: true,
            Goals: items);
    }

    private static DateOnly EndOfMonth(int year, int month) =>
        new(year, month, DateTime.DaysInMonth(year, month));

    private static PortfolioSummary ZeroSummary() =>
        new(0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);
}
