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
}
