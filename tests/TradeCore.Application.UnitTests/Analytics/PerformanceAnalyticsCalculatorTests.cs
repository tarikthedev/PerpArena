using Shouldly;
using TradeCore.Application.Modules.Analytics;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Orders;
using TradeCore.Domain.Portfolio;
using Xunit;

namespace TradeCore.Application.UnitTests.Analytics;

public sealed class PerformanceAnalyticsCalculatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OpeningFillWithFee_ShouldNotCountAsLosingClosedTrade()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var btcId = Guid.NewGuid();

        var openTrade = Trade.Create(
            Guid.NewGuid(), accountId, btcId, OrderSide.Buy,
            executionPrice: 50_000m, quantity: 0.1m, grossAmount: 5_000m,
            feeAmount: 2m, realizedPnl: -2m, executedAt: BaseTime.AddMinutes(1)).Value;

        var ledger = new[]
        {
            LedgerEntry.Create(accountId, LedgerEntryType.InitialDeposit, 100_000m, 0m, 0m, 100_000m, 0m, 0m,
                LedgerReferenceType.System, accountId, BaseTime).Value,
            LedgerEntry.Create(accountId, LedgerEntryType.FeeCharge, -2m, 0m, 0m, 99_998m, 0m, 0m,
                LedgerReferenceType.Order, openTrade.OrderId, BaseTime.AddMinutes(1)).Value
        };

        var bundle = PerformanceAnalyticsCalculator.Compute(
            userId, "alice", true, true, 100_000m, 99_998m, 0m, -2m,
            BaseTime, BaseTime.AddMinutes(5), [openTrade], ledger,
            new Dictionary<Guid, string> { [btcId] = "BTCUSDT" });

        bundle.Overview.TotalExecutions.ShouldBe(1);
        bundle.Overview.ClosedTradesCount.ShouldBe(0);
        bundle.Overview.LosingTrades.ShouldBe(0);
        bundle.Overview.TotalFeesPaid.ShouldBe(2m);
        bundle.Overview.TotalVolume.ShouldBe(5_000m);
        bundle.Overview.TraderStyle.ShouldBe("No Closed Trades");
        bundle.Overview.ConsistencyScore.ShouldBe(0);
        bundle.SymbolBreakdown.Single().Symbol.ShouldBe("BTCUSDT");
    }

    [Fact]
    public void SingleBigWin_ShouldBeEarlySampleWith100PctTopTradeShare_AndThreeTradeSpikeShouldFlagSingleTradeSpike()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var ethId = Guid.NewGuid();

        var open1 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Buy, 2_000m, 5m, 10_000m, 4m, -4m, BaseTime.AddMinutes(1)).Value;
        var close1 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Sell, 3_000m, 5m, 15_000m, 6m, 4_994m, BaseTime.AddMinutes(2)).Value;

        var oneTradeBundle = PerformanceAnalyticsCalculator.Compute(
            userId, "lucky", false, false, 100_000m, 104_990m, 0m, 4_990m,
            BaseTime, BaseTime.AddMinutes(3), [open1, close1], []);

        oneTradeBundle.Overview.ClosedTradesCount.ShouldBe(1);
        oneTradeBundle.Overview.TopTradeSharePercent.ShouldBe(100m);
        oneTradeBundle.Overview.TraderStyle.ShouldBe("Early Sample");
        oneTradeBundle.Overview.ConsistencyScore.ShouldBeLessThanOrEqualTo(45);

        // Add two more closed trades (one tiny win + one small loss) => 3 closed trades, top trade share > 90% => Single-Trade Spike!
        var open2 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Buy, 2_000m, 1m, 2_000m, 0.8m, -0.8m, BaseTime.AddMinutes(4)).Value;
        var close2 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Sell, 2_100m, 1m, 2_100m, 0.84m, 99.16m, BaseTime.AddMinutes(5)).Value;
        var open3 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Buy, 2_000m, 1m, 2_000m, 0.8m, -0.8m, BaseTime.AddMinutes(6)).Value;
        var close3 = Trade.Create(Guid.NewGuid(), accountId, ethId, OrderSide.Sell, 1_900m, 1m, 1_900m, 0.76m, -100.76m, BaseTime.AddMinutes(7)).Value;

        var spikeBundle = PerformanceAnalyticsCalculator.Compute(
            userId, "lucky", false, false, 100_000m, 104_986.8m, 0m, 4_986.8m,
            BaseTime, BaseTime.AddMinutes(8), [open1, close1, open2, close2, open3, close3], []);

        spikeBundle.Overview.ClosedTradesCount.ShouldBe(3);
        spikeBundle.Overview.TopTradeSharePercent.ShouldBeGreaterThan(90m);
        spikeBundle.Overview.TraderStyle.ShouldBe("Single-Trade Spike");
        spikeBundle.Overview.ConsistencyScore.ShouldBeLessThanOrEqualTo(45);
    }

    [Fact]
    public void SixBalancedWinners_ShouldClassifyAsConsistentTraderWithHighScore()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var solId = Guid.NewGuid();
        var trades = new List<Trade>();

        for (var i = 0; i < 6; i++)
        {
            var t = BaseTime.AddMinutes(i * 10);
            trades.Add(Trade.Create(Guid.NewGuid(), accountId, solId, OrderSide.Buy, 100m, 10m, 1_000m, 0.4m, -0.4m, t).Value);
            trades.Add(Trade.Create(Guid.NewGuid(), accountId, solId, OrderSide.Sell, 120m, 10m, 1_200m, 0.48m, 199.52m, t.AddMinutes(5)).Value);
        }

        var bundle = PerformanceAnalyticsCalculator.Compute(
            userId, "pro", true, false, 100_000m, 101_194.72m, 0m, 1_194.72m,
            BaseTime, BaseTime.AddHours(2), trades, []);

        bundle.Overview.ClosedTradesCount.ShouldBe(6);
        bundle.Overview.WinningTrades.ShouldBe(6);
        bundle.Overview.WinRatePercent.ShouldBe(100m);
        bundle.Overview.TopTradeSharePercent.ShouldBe(16.67m);
        bundle.Overview.TraderStyle.ShouldBe("Consistent Trader");
        bundle.Overview.ConsistencyScore.ShouldBeGreaterThanOrEqualTo(70);
    }

    [Fact]
    public void EquityCurve_ShouldComputePeakToTroughMaxDrawdownAndProfitFactor()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var linkId = Guid.NewGuid();

        var o1 = Trade.Create(Guid.NewGuid(), accountId, linkId, OrderSide.Buy, 20m, 100m, 2_000m, 0.8m, -0.8m, BaseTime.AddMinutes(1)).Value;
        var c1 = Trade.Create(Guid.NewGuid(), accountId, linkId, OrderSide.Sell, 120m, 100m, 12_000m, 4.8m, 10_000m, BaseTime.AddMinutes(2)).Value;
        var o2 = Trade.Create(Guid.NewGuid(), accountId, linkId, OrderSide.Buy, 20m, 100m, 2_000m, 0.8m, -0.8m, BaseTime.AddMinutes(3)).Value;
        var c2 = Trade.Create(Guid.NewGuid(), accountId, linkId, OrderSide.Sell, 10m, 100m, 1_000m, 0.4m, -5_500m, BaseTime.AddMinutes(4)).Value;

        var ledger = new[]
        {
            LedgerEntry.Create(accountId, LedgerEntryType.RealizedPnlCredit, 10_000m, 0m, 0m, 110_000m, 0m, 0m,
                LedgerReferenceType.Order, c1.OrderId, BaseTime.AddMinutes(2)).Value,
            LedgerEntry.Create(accountId, LedgerEntryType.RealizedPnlDebit, -5_500m, 0m, 0m, 104_500m, 0m, 0m,
                LedgerReferenceType.Order, c2.OrderId, BaseTime.AddMinutes(4)).Value
        };

        var bundle = PerformanceAnalyticsCalculator.Compute(
            userId, "swing", true, false, 100_000m, 104_500m, 0m, 4_500m,
            BaseTime, BaseTime.AddMinutes(10), [o1, c1, o2, c2], ledger);

        // Peak 110,000 -> Trough 104,500 => Drawdown = 5,500 / 110,000 = 5.00%
        bundle.Overview.MaxDrawdownPercent.ShouldBe(5m);
        // ProfitFactor = 10,000 / 5,500 = 1.82
        bundle.Overview.ProfitFactor.ShouldBe(1.82m);
        bundle.Overview.EquityCurve.Count.ShouldBe(4);
    }
}
