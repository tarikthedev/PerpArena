using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Application.Modules.Analytics;

public sealed record ComputedPerformanceBundle(
    PerformanceAnalyticsDto Overview,
    DirectionalStatsDto LongStats,
    DirectionalStatsDto ShortStats,
    IReadOnlyList<SymbolPerformanceDto> SymbolBreakdown);

public static class PerformanceAnalyticsCalculator
{
    private const int MaxEquityCurvePoints = 100;

    public static ComputedPerformanceBundle Compute(
        Guid userId,
        string handle,
        bool isCurrentUser,
        bool isInMarket,
        decimal initialBalance,
        decimal walletBalance,
        decimal unrealizedPnl,
        decimal accountRealizedPnl,
        DateTimeOffset accountCreatedAt,
        DateTimeOffset now,
        IReadOnlyList<Trade> tradesAscending,
        IReadOnlyList<LedgerEntry> walletLedgerAscending,
        IReadOnlyDictionary<Guid, string>? symbolMap = null)
    {
        var totalExecutions = tradesAscending.Count;
        var totalVolume = 0m;
        var totalFeesPaid = 0m;
        var liquidationCount = 0;

        var closedTrades = 0;
        var winningTrades = 0;
        var losingTrades = 0;
        var breakevenTrades = 0;

        var grossProfit = 0m;
        var grossLossAbs = 0m;
        var bestTradePnl = 0m;
        var worstTradePnl = 0m;

        var currentWinStreak = 0;
        var currentLossStreak = 0;
        var maxWinStreak = 0;
        var maxLossStreak = 0;

        var longClosed = 0;
        var longWins = 0;
        var longNetPnl = 0m;
        var longVolume = 0m;

        var shortClosed = 0;
        var shortWins = 0;
        var shortNetPnl = 0m;
        var shortVolume = 0m;

        var runningNetByInstrument = new Dictionary<Guid, decimal>();
        var symbolAccum = new Dictionary<Guid, SymbolAccumulator>();

        foreach (var trade in tradesAscending)
        {
            totalVolume = checked(totalVolume + trade.GrossAmount);
            totalFeesPaid = checked(totalFeesPaid + trade.FeeAmount);
            if (trade.IsLiquidation)
            {
                liquidationCount++;
            }

            if (!symbolAccum.TryGetValue(trade.InstrumentId, out var sym))
            {
                sym = new SymbolAccumulator();
                symbolAccum[trade.InstrumentId] = sym;
            }

            sym.TotalExecutions++;
            sym.Volume = checked(sym.Volume + trade.GrossAmount);
            sym.FeesPaid = checked(sym.FeesPaid + trade.FeeAmount);
            sym.NetRealizedPnl = checked(sym.NetRealizedPnl + trade.RealizedPnl);

            var prevNet = runningNetByInstrument.GetValueOrDefault(trade.InstrumentId, 0m);
            var signedQty = trade.Side == OrderSide.Buy ? trade.Quantity : -trade.Quantity;
            var isClosing = prevNet != 0m && ((prevNet > 0m && signedQty < 0m) || (prevNet < 0m && signedQty > 0m));

            if (isClosing)
            {
                var wasLong = prevNet > 0m;
                var pnl = trade.RealizedPnl;

                closedTrades++;
                sym.ClosedTrades++;

                if (closedTrades == 1)
                {
                    bestTradePnl = pnl;
                    worstTradePnl = pnl;
                }
                else
                {
                    if (pnl > bestTradePnl) bestTradePnl = pnl;
                    if (pnl < worstTradePnl) worstTradePnl = pnl;
                }

                if (pnl > 0m)
                {
                    winningTrades++;
                    sym.WinningTrades++;
                    grossProfit = checked(grossProfit + pnl);
                    currentWinStreak++;
                    currentLossStreak = 0;
                    if (currentWinStreak > maxWinStreak) maxWinStreak = currentWinStreak;
                }
                else if (pnl < 0m)
                {
                    losingTrades++;
                    grossLossAbs = checked(grossLossAbs + Math.Abs(pnl));
                    currentLossStreak++;
                    currentWinStreak = 0;
                    if (currentLossStreak > maxLossStreak) maxLossStreak = currentLossStreak;
                }
                else
                {
                    breakevenTrades++;
                    currentWinStreak = 0;
                    currentLossStreak = 0;
                }

                if (wasLong)
                {
                    longClosed++;
                    if (pnl > 0m) longWins++;
                    longNetPnl = checked(longNetPnl + pnl);
                    longVolume = checked(longVolume + trade.GrossAmount);
                }
                else
                {
                    shortClosed++;
                    if (pnl > 0m) shortWins++;
                    shortNetPnl = checked(shortNetPnl + pnl);
                    shortVolume = checked(shortVolume + trade.GrossAmount);
                }
            }
            else
            {
                // Opening/increasing fill fee belongs to that direction's net PnL and volume.
                if (signedQty > 0m)
                {
                    longNetPnl = checked(longNetPnl + trade.RealizedPnl);
                    longVolume = checked(longVolume + trade.GrossAmount);
                }
                else
                {
                    shortNetPnl = checked(shortNetPnl + trade.RealizedPnl);
                    shortVolume = checked(shortVolume + trade.GrossAmount);
                }
            }

            runningNetByInstrument[trade.InstrumentId] = checked(prevNet + signedQty);
        }

        var winRatePct = closedTrades > 0
            ? MoneyMath.RoundHalfEven((decimal)winningTrades / closedTrades * 100m, 2)
            : 0m;

        var avgWin = winningTrades > 0
            ? MoneyMath.RoundHalfEven(grossProfit / winningTrades, 2)
            : 0m;

        var avgLoss = losingTrades > 0
            ? MoneyMath.RoundHalfEven(grossLossAbs / losingTrades, 2)
            : 0m;

        decimal? profitFactor = grossLossAbs > 0m
            ? MoneyMath.RoundHalfEven(grossProfit / grossLossAbs, 2)
            : null;

        decimal? payoffRatio = avgLoss > 0m
            ? MoneyMath.RoundHalfEven(avgWin / avgLoss, 2)
            : null;

        var expectancy = closedTrades > 0
            ? MoneyMath.RoundHalfEven((grossProfit - grossLossAbs) / closedTrades, 2)
            : 0m;

        var topTradeSharePct = grossProfit > 0m && bestTradePnl > 0m
            ? MoneyMath.RoundHalfEven(bestTradePnl / grossProfit * 100m, 2)
            : 0m;

        var totalEquity = checked(walletBalance + unrealizedPnl);
        var totalPnl = checked(totalEquity - initialBalance);
        var returnPct = initialBalance > 0m
            ? MoneyMath.RoundHalfEven(totalPnl / initialBalance * 100m, 2)
            : 0m;

        var (equityCurve, maxDrawdownPct) = BuildEquityCurve(
            initialBalance,
            totalEquity,
            accountCreatedAt,
            now,
            walletLedgerAscending);

        var traderStyle = ClassifyTraderStyle(
            closedTrades,
            totalPnl,
            winRatePct,
            profitFactor,
            topTradeSharePct,
            maxDrawdownPct,
            liquidationCount,
            grossProfit);

        var consistencyScore = ComputeConsistencyScore(
            closedTrades,
            winRatePct,
            profitFactor,
            topTradeSharePct,
            maxDrawdownPct,
            liquidationCount,
            traderStyle);

        var overview = new PerformanceAnalyticsDto(
            UserId: userId,
            Handle: handle,
            IsCurrentUser: isCurrentUser,
            Rank: 0,
            IsInMarket: isInMarket,
            InitialBalance: initialBalance,
            WalletBalance: walletBalance,
            TotalEquity: totalEquity,
            UnrealizedPnl: unrealizedPnl,
            RealizedPnl: accountRealizedPnl,
            TotalPnl: totalPnl,
            ReturnPercent: returnPct,
            TotalExecutions: totalExecutions,
            ClosedTradesCount: closedTrades,
            WinningTrades: winningTrades,
            LosingTrades: losingTrades,
            BreakevenTrades: breakevenTrades,
            WinRatePercent: winRatePct,
            ProfitFactor: profitFactor,
            PayoffRatio: payoffRatio,
            Expectancy: expectancy,
            AverageWin: avgWin,
            AverageLoss: avgLoss,
            BestTradePnl: bestTradePnl,
            WorstTradePnl: worstTradePnl,
            TopTradeSharePercent: topTradeSharePct,
            MaxDrawdownPercent: maxDrawdownPct,
            MaxWinStreak: maxWinStreak,
            MaxLossStreak: maxLossStreak,
            LiquidationCount: liquidationCount,
            TotalVolume: MoneyMath.RoundHalfEven(totalVolume, 2),
            TotalFeesPaid: MoneyMath.RoundHalfEven(totalFeesPaid, 4),
            TraderStyle: traderStyle,
            ConsistencyScore: consistencyScore,
            EquityCurve: equityCurve,
            ComputedAt: now);

        var longStats = new DirectionalStatsDto(
            "Long",
            longClosed,
            longWins,
            longClosed > 0 ? MoneyMath.RoundHalfEven((decimal)longWins / longClosed * 100m, 2) : 0m,
            MoneyMath.RoundHalfEven(longNetPnl, 4),
            MoneyMath.RoundHalfEven(longVolume, 2));

        var shortStats = new DirectionalStatsDto(
            "Short",
            shortClosed,
            shortWins,
            shortClosed > 0 ? MoneyMath.RoundHalfEven((decimal)shortWins / shortClosed * 100m, 2) : 0m,
            MoneyMath.RoundHalfEven(shortNetPnl, 4),
            MoneyMath.RoundHalfEven(shortVolume, 2));

        IReadOnlyList<SymbolPerformanceDto> symbolBreakdown = symbolMap is null
            ? []
            : symbolAccum
                .Select(kvp =>
                {
                    var symName = symbolMap.GetValueOrDefault(kvp.Key, kvp.Key.ToString("N")[..8]);
                    var s = kvp.Value;
                    return new SymbolPerformanceDto(
                        symName,
                        s.TotalExecutions,
                        s.ClosedTrades,
                        s.WinningTrades,
                        s.ClosedTrades > 0 ? MoneyMath.RoundHalfEven((decimal)s.WinningTrades / s.ClosedTrades * 100m, 2) : 0m,
                        MoneyMath.RoundHalfEven(s.Volume, 2),
                        MoneyMath.RoundHalfEven(s.FeesPaid, 4),
                        MoneyMath.RoundHalfEven(s.NetRealizedPnl, 4));
                })
                .OrderByDescending(x => x.Volume)
                .ToList();

        return new ComputedPerformanceBundle(overview, longStats, shortStats, symbolBreakdown);
    }

    private static (IReadOnlyList<EquityCurvePointDto> Curve, decimal MaxDrawdownPercent) BuildEquityCurve(
        decimal initialBalance,
        decimal liveEquity,
        DateTimeOffset accountCreatedAt,
        DateTimeOffset now,
        IReadOnlyList<LedgerEntry> walletLedgerAscending)
    {
        var rawPoints = new List<(DateTimeOffset Timestamp, decimal Equity)>
        {
            (accountCreatedAt, initialBalance)
        };

        var nonDeposit = walletLedgerAscending
            .Where(e => e.EntryType != LedgerEntryType.InitialDeposit)
            .ToList();

        for (var i = 0; i < nonDeposit.Count; i++)
        {
            var entry = nonDeposit[i];
            // Group consecutive wallet-changing entries with the same ReferenceId so fee + PnL settle as one point.
            while (i + 1 < nonDeposit.Count && nonDeposit[i + 1].ReferenceId == entry.ReferenceId)
            {
                i++;
                entry = nonDeposit[i];
            }

            var equityAfter = checked(entry.AvailableBalanceAfter + entry.ReservedBalanceAfter + entry.PositionMarginAfter);
            rawPoints.Add((entry.CreatedAt, equityAfter));
        }

        // Always append live mark-to-market equity point.
        rawPoints.Add((now, liveEquity));

        var peakEquity = initialBalance;
        var maxDrawdownPct = 0m;
        var computed = new List<EquityCurvePointDto>(rawPoints.Count);

        foreach (var (ts, eq) in rawPoints)
        {
            if (eq > peakEquity)
            {
                peakEquity = eq;
            }

            var ddPct = peakEquity > 0m
                ? MoneyMath.RoundHalfEven((peakEquity - eq) / peakEquity * 100m, 2)
                : 0m;
            if (ddPct > maxDrawdownPct)
            {
                maxDrawdownPct = ddPct;
            }

            var retPct = initialBalance > 0m
                ? MoneyMath.RoundHalfEven((eq - initialBalance) / initialBalance * 100m, 2)
                : 0m;

            computed.Add(new EquityCurvePointDto(
                ts,
                MoneyMath.RoundHalfEven(eq, 2),
                retPct,
                ddPct));
        }

        if (computed.Count <= MaxEquityCurvePoints)
        {
            return (computed, maxDrawdownPct);
        }

        var preserved = new SortedSet<int> { 0, computed.Count - 1 };

        var peakIdx = 0;
        var maxDdIdx = 0;
        for (var i = 1; i < computed.Count; i++)
        {
            if (computed[i].Equity > computed[peakIdx].Equity) peakIdx = i;
            if (computed[i].DrawdownPercent > computed[maxDdIdx].DrawdownPercent) maxDdIdx = i;
        }

        preserved.Add(peakIdx);
        preserved.Add(maxDdIdx);

        var remainingSlots = MaxEquityCurvePoints - preserved.Count;
        var step = (double)(computed.Count - 1) / (remainingSlots + 1);
        for (var i = 1; i <= remainingSlots; i++)
        {
            preserved.Add(Math.Clamp((int)Math.Round(i * step), 0, computed.Count - 1));
        }

        var downsampled = preserved.Select(idx => computed[idx]).ToList();
        return (downsampled, maxDrawdownPct);
    }

    private static string ClassifyTraderStyle(
        int closedTrades,
        decimal totalPnl,
        decimal winRatePct,
        decimal? profitFactor,
        decimal topTradeSharePct,
        decimal maxDrawdownPct,
        int liquidationCount,
        decimal grossProfit)
    {
        if (closedTrades == 0)
        {
            return "No Closed Trades";
        }

        if (closedTrades < 3)
        {
            return "Early Sample";
        }

        if (liquidationCount > 0 && totalPnl < 0m)
        {
            return "Liquidation-Prone";
        }

        if (grossProfit > 0m && ((topTradeSharePct >= 70m && closedTrades < 10) || topTradeSharePct >= 75m))
        {
            return "Single-Trade Spike";
        }

        if (maxDrawdownPct >= 25m || (winRatePct < 35m && (profitFactor ?? 0m) < 1.2m))
        {
            return "High-Risk Gambler";
        }

        if (closedTrades >= 5 && winRatePct >= 45m && (profitFactor is null || profitFactor >= 1.3m) && topTradeSharePct < 60m && maxDrawdownPct < 15m)
        {
            return "Consistent Trader";
        }

        if (closedTrades >= 3 && totalPnl > 0m && topTradeSharePct < 65m)
        {
            return "Disciplined Grinder";
        }

        return "Developing";
    }

    private static int ComputeConsistencyScore(
        int closedTrades,
        decimal winRatePct,
        decimal? profitFactor,
        decimal topTradeSharePct,
        decimal maxDrawdownPct,
        int liquidationCount,
        string traderStyle)
    {
        if (closedTrades == 0)
        {
            return 0;
        }

        // 1. Sample depth: up to 25 pts at 10+ closed trades.
        var sampleScore = Math.Min(25m, closedTrades / 10m * 25m);

        // 2. Diversification (penalizes single-trade reliance): up to 25 pts.
        var diversificationScore = Math.Max(0m, 100m - topTradeSharePct) * 0.25m;

        // 3. Edge quality (win rate + profit factor): up to 30 pts.
        var effectivePf = profitFactor ?? (winRatePct > 0m ? 2.5m : 0m);
        var pfComponent = Math.Min(15m, effectivePf / 2.0m * 15m);
        var wrComponent = Math.Min(15m, winRatePct / 65m * 15m);
        var edgeScore = pfComponent + wrComponent;

        // 4. Drawdown control: up to 20 pts, minus 15 per liquidation.
        var drawdownScore = Math.Max(0m, 20m - maxDrawdownPct);
        var liqPenalty = liquidationCount * 15m;

        var raw = sampleScore + diversificationScore + edgeScore + drawdownScore - liqPenalty;
        var score = (int)Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), 0m, 100m);

        if (closedTrades < 3 || traderStyle == "Single-Trade Spike")
        {
            score = Math.Min(score, 45);
        }

        return score;
    }

    private sealed class SymbolAccumulator
    {
        public int TotalExecutions { get; set; }
        public int ClosedTrades { get; set; }
        public int WinningTrades { get; set; }
        public decimal Volume { get; set; }
        public decimal FeesPaid { get; set; }
        public decimal NetRealizedPnl { get; set; }
    }
}
