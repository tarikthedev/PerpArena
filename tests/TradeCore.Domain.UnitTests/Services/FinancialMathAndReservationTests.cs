using Shouldly;
using TradeCore.Domain.Common;
using TradeCore.Domain.Services;
using Xunit;

namespace TradeCore.Domain.UnitTests.Services;

public sealed class FinancialMathAndReservationTests
{
    [Fact]
    public void MoneyMath_ShouldRoundCeilingFloorAndCheckSteps()
    {
        MoneyMath.CeilingToScale(1.000000001m).ShouldBe(1.00000001m);
        MoneyMath.CeilingToScale(1.25000000m).ShouldBe(1.25m);
        MoneyMath.FloorToScale(1.000000009m).ShouldBe(1.00000000m);
        MoneyMath.RoundHalfEven(1.123456785m).ShouldBe(1.12345678m);

        MoneyMath.IsMultipleOfStep(0.05m, 0.01m).ShouldBeTrue();
        MoneyMath.IsMultipleOfStep(0.055m, 0.01m).ShouldBeFalse();
        MoneyMath.IsMultipleOfStep(1m, 0m).ShouldBeFalse();
    }

    [Fact]
    public void PercentageFeeCalculator_ShouldSupportZeroAndCeilingFees()
    {
        var calculator = new PercentageFeeCalculator();
        calculator.CalculateFee(1_000m, 0m).ShouldBe(0m);
        calculator.CalculateFee(100m, 0.001m).ShouldBe(0.1m);
        calculator.CalculateFee(0.000001m, 0.001m).ShouldBe(0.00000001m);
    }

    [Fact]
    public void FuturesMarginCalculator_ShouldComputeLeveragedOrderReserves()
    {
        // Limit order 1 BTC @ 50,000 at 10x leverage, 0% fee => 5,000 margin
        var limit = FuturesMarginCalculator.CalculateOrderReserve(1m, 50_000m, 10, 0m);
        limit.IsSuccess.ShouldBeTrue();
        limit.Value.ReserveAmount.ShouldBe(5_000m);

        // Market order 1 BTC @ 50,000 with 2% buffer at 5x leverage => cap = 51,000, margin = 10,200
        var market = FuturesMarginCalculator.CalculateMarketOrderReserve(1m, 50_000m, 0.02m, 5, 0m);
        market.IsSuccess.ShouldBeTrue();
        market.Value.EffectiveCapPrice.ShouldBe(51_000m);
        market.Value.ReserveAmount.ShouldBe(10_200m);
    }

    [Fact]
    public void FuturesMarginCalculator_ThreeWayFractionalFills_ShouldLeaveZeroDust()
    {
        const decimal totalQty = 1m;
        const decimal capPrice = 50_000m;
        const int leverage = 10;
        const decimal feeRate = 0.0004m;

        var initial = FuturesMarginCalculator.CalculateOrderReserve(totalQty, capPrice, leverage, feeRate).Value;
        var remainingQty = totalQty;
        var remainingReserve = initial.ReserveAmount;
        decimal[] slices = [0.33333333m, 0.33333333m, 0.33333334m];
        var totalConsumed = 0m;

        foreach (var slice in slices)
        {
            remainingQty -= slice;
            var step = FuturesMarginCalculator.CalculateOrderReserveStep(
                remainingReserve, remainingQty, capPrice, leverage, feeRate).Value;
            totalConsumed += step.ReserveToConsume;
            remainingReserve = step.NewRemainingReserved;
        }

        remainingQty.ShouldBe(0m);
        remainingReserve.ShouldBe(0m);
        totalConsumed.ShouldBe(initial.ReserveAmount);
    }

    [Fact]
    public void FuturesMarginCalculator_CrossLiquidationPrice_ShouldMatchExactMath()
    {
        // Wallet = 10,000 USD, Long 1 BTC @ 50,000, MMR = 0.5%
        // LiqPrice = (50,000 - 10,000 / 1) / 0.995 = 40,201.00502513
        var longLiq = FuturesMarginCalculator.CalculateCrossLiquidationPrice(1m, 50_000m, 0.005m, 10_000m);
        longLiq.ShouldNotBeNull();
        longLiq!.Value.ShouldBe(40_201.00502513m);

        // Wallet = 10,000 USD, Short 1 BTC @ 50,000, MMR = 0.5%
        // LiqPrice = (50,000 + 10,000 / 1) / 1.005 = 59,701.49253731
        var shortLiq = FuturesMarginCalculator.CalculateCrossLiquidationPrice(-1m, 50_000m, 0.005m, 10_000m);
        shortLiq.ShouldNotBeNull();
        shortLiq!.Value.ShouldBe(59_701.49253731m);

        // Over-collateralized long (wallet > entry notional) cannot liquidate above 0
        FuturesMarginCalculator.CalculateCrossLiquidationPrice(1m, 50_000m, 0.005m, 100_000m).ShouldBeNull();
    }
}
