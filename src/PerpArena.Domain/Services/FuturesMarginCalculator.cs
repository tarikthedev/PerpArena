using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;

namespace PerpArena.Domain.Services;

public sealed record ReserveCalculation(decimal EffectiveCapPrice, decimal ReserveAmount);

public sealed record OrderReserveStep(decimal ReserveToConsume, decimal NewRemainingReserved);

public static class FuturesMarginCalculator
{
    public static Result<ReserveCalculation> CalculateOrderReserve(
        decimal quantity,
        decimal capPrice,
        int leverage,
        decimal feeRate)
    {
        if (quantity <= 0m)
        {
            return Error.Validation("margin.invalid_quantity", "Quantity must be greater than zero.");
        }

        if (capPrice <= 0m)
        {
            return Error.Validation("margin.invalid_price", "Price must be greater than zero.");
        }

        if (leverage is < TradingAccount.MinLeverage or > TradingAccount.MaxLeverage)
        {
            return Error.Validation("margin.invalid_leverage", $"Leverage must be between {TradingAccount.MinLeverage} and {TradingAccount.MaxLeverage}.");
        }

        if (feeRate < 0m || feeRate >= 1m)
        {
            return Error.Validation("margin.invalid_fee_rate", "Fee rate must be in the range [0, 1).");
        }

        checked
        {
            var notional = quantity * capPrice;
            var initialMargin = MoneyMath.CeilingToScale(notional / leverage);
            var fee = feeRate == 0m ? 0m : MoneyMath.CeilingToScale(notional * feeRate);
            return Result.Success(new ReserveCalculation(capPrice, initialMargin + fee));
        }
    }

    public static Result<ReserveCalculation> CalculateMarketOrderReserve(
        decimal quantity,
        decimal referencePrice,
        decimal slippageBuffer,
        int leverage,
        decimal feeRate)
    {
        if (quantity <= 0m)
        {
            return Error.Validation("margin.invalid_quantity", "Quantity must be greater than zero.");
        }

        if (referencePrice <= 0m)
        {
            return Error.Validation("margin.invalid_reference_price", "Reference price must be greater than zero.");
        }

        if (slippageBuffer < 0m)
        {
            return Error.Validation("margin.invalid_slippage_buffer", "Slippage buffer cannot be negative.");
        }

        var capPrice = MoneyMath.CeilingToScale(checked(referencePrice * (1m + slippageBuffer)));
        return CalculateOrderReserve(quantity, capPrice, leverage, feeRate);
    }

    public static Result<OrderReserveStep> CalculateOrderReserveStep(
        decimal remainingReservedBefore,
        decimal newRemainingQuantity,
        decimal effectiveCapPrice,
        int leverage,
        decimal feeRate)
    {
        if (remainingReservedBefore < 0m)
        {
            return Error.Validation("margin.negative_reserved", "Remaining reserved margin cannot be negative.");
        }

        if (newRemainingQuantity < 0m)
        {
            return Error.Validation("margin.negative_remaining_qty", "Remaining quantity cannot be negative.");
        }

        if (remainingReservedBefore == 0m)
        {
            return Result.Success(new OrderReserveStep(0m, 0m));
        }

        if (newRemainingQuantity == 0m)
        {
            // Force exact zero remaining reserve on final fill to eliminate rounding dust.
            return Result.Success(new OrderReserveStep(remainingReservedBefore, 0m));
        }

        var requiredResult = CalculateOrderReserve(newRemainingQuantity, effectiveCapPrice, leverage, feeRate);
        if (requiredResult.IsFailure)
        {
            return requiredResult.Error;
        }

        var requiredForRemaining = requiredResult.Value.ReserveAmount;
        var reserveToConsume = remainingReservedBefore > requiredForRemaining
            ? remainingReservedBefore - requiredForRemaining
            : 0m;
        var newRemainingReserved = remainingReservedBefore - reserveToConsume;

        return Result.Success(new OrderReserveStep(reserveToConsume, newRemainingReserved));
    }

    public static decimal CalculateMaintenanceMargin(
        decimal absQuantity,
        decimal markPrice,
        decimal maintenanceMarginRate)
    {
        if (absQuantity <= 0m || markPrice <= 0m || maintenanceMarginRate <= 0m)
        {
            return 0m;
        }

        return MoneyMath.CeilingToScale(checked(absQuantity * markPrice * maintenanceMarginRate));
    }

    /// <summary>
    /// Computes the cross-margin liquidation price for one position given the equity available from wallet + other positions.
    /// otherCrossEquity = WalletBalance + sum(other unrealized PnL) - sum(other maintenance margin).
    /// Returns null if the position cannot liquidate above zero (e.g., heavily over-collateralized long).
    /// </summary>
    public static decimal? CalculateCrossLiquidationPrice(
        decimal netQuantity,
        decimal entryPrice,
        decimal maintenanceMarginRate,
        decimal otherCrossEquity)
    {
        if (netQuantity == 0m || entryPrice <= 0m || maintenanceMarginRate <= 0m || maintenanceMarginRate >= 1m)
        {
            return null;
        }

        checked
        {
            if (netQuantity > 0m)
            {
                var denom = 1m - maintenanceMarginRate;
                var raw = (entryPrice - (otherCrossEquity / netQuantity)) / denom;
                return raw <= 0m ? null : MoneyMath.RoundHalfEven(raw);
            }
            else
            {
                var absQty = -netQuantity;
                var denom = 1m + maintenanceMarginRate;
                var raw = (entryPrice + (otherCrossEquity / absQty)) / denom;
                return raw <= 0m ? null : MoneyMath.RoundHalfEven(raw);
            }
        }
    }
}
