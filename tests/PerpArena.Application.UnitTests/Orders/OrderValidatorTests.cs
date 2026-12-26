using Shouldly;
using PerpArena.Application.Modules.Orders;
using PerpArena.Domain.Orders;
using Xunit;

namespace PerpArena.Application.UnitTests.Orders;

public sealed class OrderValidatorTests
{
    private readonly PlaceOrderRequestValidator _validator = new();

    [Fact]
    public void Validator_ShouldAcceptValidMarketLimitAndStopLossRequests()
    {
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Market, 10m))
            .IsValid.ShouldBeTrue();

        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Limit, 10m, LimitPrice: 150m))
            .IsValid.ShouldBeTrue();

        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Sell, OrderType.StopLoss, 10m, StopPrice: 140m))
            .IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Validator_ShouldRejectInvalidPriceCombinations()
    {
        // Market with LimitPrice
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Market, 1m, LimitPrice: 100m))
            .IsValid.ShouldBeFalse();

        // Limit without LimitPrice
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Limit, 1m))
            .IsValid.ShouldBeFalse();

        // Limit with StopPrice
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Limit, 1m, LimitPrice: 100m, StopPrice: 95m))
            .IsValid.ShouldBeFalse();

        // StopLoss without StopPrice
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Sell, OrderType.StopLoss, 1m))
            .IsValid.ShouldBeFalse();

        // Non-positive quantity
        _validator.Validate(new PlaceOrderRequest("AAPL", OrderSide.Buy, OrderType.Market, 0m))
            .IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Validator_ShouldValidateTakeProfitAndBracketTpSlRules()
    {
        // Valid TakeProfit order
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Sell, OrderType.TakeProfit, 0.1m, StopPrice: 72_000m, ReduceOnly: true))
            .IsValid.ShouldBeTrue();

        // TakeProfit missing StopPrice
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Sell, OrderType.TakeProfit, 0.1m))
            .IsValid.ShouldBeFalse();

        // Valid Long bracket
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Buy, OrderType.Market, 0.1m, TakeProfitPrice: 75_000m, StopLossPrice: 65_000m))
            .IsValid.ShouldBeTrue();

        // Invalid Long bracket (SL >= TP)
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Buy, OrderType.Market, 0.1m, TakeProfitPrice: 65_000m, StopLossPrice: 70_000m))
            .IsValid.ShouldBeFalse();

        // Valid Short bracket
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Sell, OrderType.Limit, 0.1m, LimitPrice: 70_000m, TakeProfitPrice: 65_000m, StopLossPrice: 73_000m))
            .IsValid.ShouldBeTrue();

        // Invalid Short bracket (TP >= SL)
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Sell, OrderType.Limit, 0.1m, LimitPrice: 70_000m, TakeProfitPrice: 74_000m, StopLossPrice: 72_000m))
            .IsValid.ShouldBeFalse();

        // ReduceOnly with attached TP/SL must fail
        _validator.Validate(new PlaceOrderRequest("BTCUSDT", OrderSide.Sell, OrderType.Market, 0.1m, ReduceOnly: true, TakeProfitPrice: 65_000m))
            .IsValid.ShouldBeFalse();
    }
}
