using Shouldly;
using TradeCore.Domain.Orders;
using TradeCore.Domain.Portfolio;
using Xunit;

namespace TradeCore.Domain.UnitTests.Orders;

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
}
