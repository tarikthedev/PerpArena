using Shouldly;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using Xunit;

namespace PerpArena.Domain.UnitTests.Orders;

public sealed class OrderAndPositionStateMachineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Order_FullLifecycle_PartialThenFullFill_ShouldUpdateAveragePriceAndBlockCancel()
    {
        var order = Order.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(),
            OrderSide.Buy, OrderType.Limit,
            quantity: 10m, limitPrice: 100m, stopPrice: null, effectiveCapPrice: 100m,
            initialReservedAmount: 200m, idempotencyKey: "k-1", Now, leverage: 5).Value;

        order.Status.ShouldBe(OrderStatus.Open);
        order.Trigger(Now).Error.Code.ShouldBe("order.invalid_state_transition");

        order.ApplyFill(4m, 98m, 120m, Now.AddSeconds(1)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(OrderStatus.PartiallyFilled);
        order.FilledQuantity.ShouldBe(4m);
        order.RemainingQuantity.ShouldBe(6m);
        order.AverageFillPrice.ShouldBe(98m);

        order.ApplyFill(6m, 100m, 0.01m, Now.AddSeconds(2)).Error.Code.ShouldBe("order.unreleased_reserve_on_fill");

        order.ApplyFill(6m, 100m, 0m, Now.AddSeconds(2)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(OrderStatus.Filled);
        order.IsTerminal.ShouldBeTrue();
        order.RemainingReservedAmount.ShouldBe(0m);
        order.AverageFillPrice.ShouldBe(99.2m);

        order.Cancel(Now.AddSeconds(3)).Error.Code.ShouldBe("order.already_filled");
    }

    [Fact]
    public void Position_LongIncreasePartialCloseAndFlipToShort_ShouldBeExact()
    {
        var position = Position.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Now, leverage: 10).Value;

        // Open Long 1 @ 50,000 (10x -> margin = 5,000)
        var open = position.ApplyFuturesFill(OrderSide.Buy, 1m, 50_000m, 10, 0m, Now);
        open.IsSuccess.ShouldBeTrue();
        open.Value.AddedPositionMargin.ShouldBe(5_000m);
        open.Value.DidFlip.ShouldBeFalse();
        position.PositionSide.ShouldBe("Long");
        position.NetQuantity.ShouldBe(1m);
        position.InitialMargin.ShouldBe(5_000m);
        position.AverageEntryPrice.ShouldBe(50_000m);

        // Increase Long 1 @ 52,000 (avg entry = 51,000, margin = 10,200)
        var add = position.ApplyFuturesFill(OrderSide.Buy, 1m, 52_000m, 10, 0m, Now.AddSeconds(1));
        add.IsSuccess.ShouldBeTrue();
        position.NetQuantity.ShouldBe(2m);
        position.AverageEntryPrice.ShouldBe(51_000m);
        position.InitialMargin.ShouldBe(10_200m);
        position.CalculateUnrealizedPnl(53_000m).ShouldBe(4_000m);

        // Partial close Sell 1 @ 53,000 -> PnL = +2,000, released margin = 5,100
        var partial = position.ApplyFuturesFill(OrderSide.Sell, 1m, 53_000m, 10, 0m, Now.AddSeconds(2));
        partial.IsSuccess.ShouldBeTrue();
        partial.Value.RawRealizedPnl.ShouldBe(2_000m);
        partial.Value.ReleasedPositionMargin.ShouldBe(5_100m);
        position.NetQuantity.ShouldBe(1m);
        position.InitialMargin.ShouldBe(5_100m);

        // Flip Sell 2.5 @ 50,000 -> closes 1 Long (-1,000 PnL, releases 5,100), opens 1.5 Short @ 50,000 (margin = 7,500)
        var flip = position.ApplyFuturesFill(OrderSide.Sell, 2.5m, 50_000m, 10, 0m, Now.AddSeconds(3));
        flip.IsSuccess.ShouldBeTrue();
        flip.Value.DidFlip.ShouldBeTrue();
        flip.Value.ClosedQuantity.ShouldBe(1m);
        flip.Value.OpenedQuantity.ShouldBe(1.5m);
        flip.Value.RawRealizedPnl.ShouldBe(-1_000m);
        flip.Value.ReleasedPositionMargin.ShouldBe(5_100m);
        flip.Value.AddedPositionMargin.ShouldBe(7_500m);
        position.PositionSide.ShouldBe("Short");
        position.NetQuantity.ShouldBe(-1.5m);
        position.AverageEntryPrice.ShouldBe(50_000m);
        position.InitialMargin.ShouldBe(7_500m);
        position.CumulativeRealizedPnl.ShouldBe(1_000m);

        // Short Unrealized PnL when mark drops to 48,000 -> +3,000
        position.CalculateUnrealizedPnl(48_000m).ShouldBe(3_000m);

        // Close Short completely @ 48,000 -> +3,000 PnL, exact 0 margin left
        var closeAll = position.ApplyFuturesFill(OrderSide.Buy, 1.5m, 48_000m, 10, 0m, Now.AddSeconds(4));
        closeAll.IsSuccess.ShouldBeTrue();
        closeAll.Value.RawRealizedPnl.ShouldBe(3_000m);
        closeAll.Value.ReleasedPositionMargin.ShouldBe(7_500m);
        position.PositionSide.ShouldBe("Flat");
        position.NetQuantity.ShouldBe(0m);
        position.InitialMargin.ShouldBe(0m);
        position.AverageEntryPrice.ShouldBe(0m);
        position.CumulativeRealizedPnl.ShouldBe(4_000m);
    }

    [Fact]
    public void Order_TakeProfit_ShouldStartPendingTriggerAndTransitionToOpenAndFilled()
    {
        var missingStop = Order.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(),
            OrderSide.Sell, OrderType.TakeProfit,
            quantity: 1m, limitPrice: null, stopPrice: null, effectiveCapPrice: null,
            initialReservedAmount: 0m, idempotencyKey: "tp-missing", Now, leverage: 5, reduceOnly: true);
        missingStop.IsFailure.ShouldBeTrue();
        missingStop.Error.Code.ShouldBe("order.stop_price_required");

        var tp = Order.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(),
            OrderSide.Sell, OrderType.TakeProfit,
            quantity: 2m, limitPrice: null, stopPrice: 70_000m, effectiveCapPrice: null,
            initialReservedAmount: 0m, idempotencyKey: "tp-valid", Now, leverage: 5, reduceOnly: true).Value;

        tp.Status.ShouldBe(OrderStatus.PendingTrigger);
        tp.Trigger(Now.AddSeconds(1)).IsSuccess.ShouldBeTrue();
        tp.Status.ShouldBe(OrderStatus.Open);
        tp.TriggeredAt.ShouldBe(Now.AddSeconds(1));

        tp.ApplyFill(2m, 70_100m, 0m, Now.AddSeconds(2)).IsSuccess.ShouldBeTrue();
        tp.Status.ShouldBe(OrderStatus.Filled);
    }

    [Fact]
    public void Order_BracketTpSlValidation_ShouldEnforceSideBoundsAndEntryOnly()
    {
        var acctId = Guid.CreateVersion7();
        var instId = Guid.CreateVersion7();

        // Long with SL >= TP must fail
        var badLong = Order.Create(
            acctId, instId, OrderSide.Buy, OrderType.Market, 1m,
            limitPrice: null, stopPrice: null, effectiveCapPrice: 100m, initialReservedAmount: 20m,
            idempotencyKey: "bad-long-bracket", Now, leverage: 5,
            takeProfitPrice: 95m, stopLossPrice: 98m);
        badLong.IsFailure.ShouldBeTrue();
        badLong.Error.Code.ShouldBe("order.invalid_tp_sl_bounds");

        // Short with TP >= SL must fail
        var badShort = Order.Create(
            acctId, instId, OrderSide.Sell, OrderType.Limit, 1m,
            limitPrice: 100m, stopPrice: null, effectiveCapPrice: 100m, initialReservedAmount: 20m,
            idempotencyKey: "bad-short-bracket", Now, leverage: 5,
            takeProfitPrice: 105m, stopLossPrice: 102m);
        badShort.IsFailure.ShouldBeTrue();
        badShort.Error.Code.ShouldBe("order.invalid_tp_sl_bounds");

        // Reduce-only order cannot attach TP/SL
        var roBracket = Order.Create(
            acctId, instId, OrderSide.Sell, OrderType.Market, 1m,
            limitPrice: null, stopPrice: null, effectiveCapPrice: null, initialReservedAmount: 0m,
            idempotencyKey: "ro-bracket", Now, leverage: 5, reduceOnly: true,
            takeProfitPrice: 90m);
        roBracket.IsFailure.ShouldBeTrue();
        roBracket.Error.Code.ShouldBe("order.bracket_not_allowed");

        // Valid Long bracket succeeds
        var goodLong = Order.Create(
            acctId, instId, OrderSide.Buy, OrderType.Market, 1m,
            limitPrice: null, stopPrice: null, effectiveCapPrice: 102m, initialReservedAmount: 20.4m,
            idempotencyKey: "good-long-bracket", Now, leverage: 5,
            takeProfitPrice: 110m, stopLossPrice: 95m);
        goodLong.IsSuccess.ShouldBeTrue();
        goodLong.Value.TakeProfitPrice.ShouldBe(110m);
        goodLong.Value.StopLossPrice.ShouldBe(95m);
    }
}
