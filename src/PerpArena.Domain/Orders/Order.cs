using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;

namespace PerpArena.Domain.Orders;

public sealed class Order : AggregateRoot
{
    private Order()
    {
    }

    private Order(
        Guid id,
        Guid accountId,
        Guid instrumentId,
        OrderSide side,
        OrderType type,
        OrderStatus status,
        decimal quantity,
        decimal? limitPrice,
        decimal? stopPrice,
        decimal? effectiveCapPrice,
        decimal initialReservedAmount,
        int leverage,
        bool reduceOnly,
        bool isLiquidation,
        string idempotencyKey,
        DateTimeOffset utcNow,
        decimal? takeProfitPrice = null,
        decimal? stopLossPrice = null,
        Guid? parentOrderId = null,
        Guid? ocoGroupId = null)
        : base(id)
    {
        AccountId = accountId;
        InstrumentId = instrumentId;
        Side = side;
        Type = type;
        Status = status;
        Quantity = quantity;
        FilledQuantity = 0m;
        LimitPrice = limitPrice;
        StopPrice = stopPrice;
        EffectiveCapPrice = effectiveCapPrice;
        TakeProfitPrice = takeProfitPrice;
        StopLossPrice = stopLossPrice;
        ParentOrderId = parentOrderId;
        OcoGroupId = ocoGroupId;
        InitialReservedAmount = initialReservedAmount;
        RemainingReservedAmount = initialReservedAmount;
        Leverage = leverage;
        ReduceOnly = reduceOnly;
        IsLiquidation = isLiquidation;
        IdempotencyKey = idempotencyKey;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public long SequenceNumber { get; private set; }

    public Guid AccountId { get; private set; }

    public Guid InstrumentId { get; private set; }

    public OrderSide Side { get; private set; }

    public OrderType Type { get; private set; }

    public OrderStatus Status { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal FilledQuantity { get; private set; }

    public decimal RemainingQuantity => checked(Quantity - FilledQuantity);

    public decimal? LimitPrice { get; private set; }

    public decimal? StopPrice { get; private set; }

    public decimal? EffectiveCapPrice { get; private set; }

    public decimal? TakeProfitPrice { get; private set; }

    public decimal? StopLossPrice { get; private set; }

    public Guid? ParentOrderId { get; private set; }

    public Guid? OcoGroupId { get; private set; }

    public decimal InitialReservedAmount { get; private set; }

    public decimal RemainingReservedAmount { get; private set; }

    public int Leverage { get; private set; } = 5;

    public bool ReduceOnly { get; private set; }

    public bool IsLiquidation { get; private set; }

    public decimal? AverageFillPrice { get; private set; }

    public string? RejectionReason { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public bool IsTerminal => Status is OrderStatus.Filled or OrderStatus.Cancelled or OrderStatus.Rejected;

    public bool IsActive => Status is OrderStatus.PendingTrigger or OrderStatus.Open or OrderStatus.PartiallyFilled;

    public DateTimeOffset? TriggeredAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Result Trigger(DateTimeOffset utcNow)
    {
        if (Status != OrderStatus.PendingTrigger || Type is not (OrderType.StopLoss or OrderType.TakeProfit))
        {
            return Result.Failure(Error.Conflict(
                "order.invalid_state_transition",
                $"Cannot trigger order in status '{Status}' with type '{Type}'."));
        }

        Status = OrderStatus.Open;
        TriggeredAt = utcNow;
        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result ApplyFill(
        decimal fillQuantity,
        decimal executionPrice,
        decimal newRemainingReservedAmount,
        DateTimeOffset utcNow)
    {
        if (Status is not (OrderStatus.Open or OrderStatus.PartiallyFilled))
        {
            return Result.Failure(Error.Conflict(
                "order.invalid_state_transition",
                $"Cannot fill order in status '{Status}'."));
        }

        if (fillQuantity <= 0m)
        {
            return Result.Failure(Error.Validation("order.invalid_fill_quantity", "Fill quantity must be greater than zero."));
        }

        if (fillQuantity > RemainingQuantity)
        {
            return Result.Failure(Error.BusinessRule(
                "order.fill_exceeds_remaining",
                $"Fill quantity ({fillQuantity}) exceeds remaining quantity ({RemainingQuantity})."));
        }

        if (executionPrice <= 0m)
        {
            return Result.Failure(Error.Validation("order.invalid_execution_price", "Execution price must be greater than zero."));
        }

        if (newRemainingReservedAmount < 0m || newRemainingReservedAmount > RemainingReservedAmount)
        {
            return Result.Failure(Error.BusinessRule(
                "order.invalid_remaining_reserved",
                "New remaining reserved amount must be between zero and current remaining reserved amount."));
        }

        var newFilledQuantity = checked(FilledQuantity + fillQuantity);
        var isFullFill = newFilledQuantity == Quantity;
        if (isFullFill && newRemainingReservedAmount != 0m)
        {
            return Result.Failure(Error.BusinessRule(
                "order.unreleased_reserve_on_fill",
                "Remaining reserved amount must be zero when order is fully filled."));
        }

        var priorNotional = AverageFillPrice.HasValue
            ? checked(AverageFillPrice.Value * FilledQuantity)
            : 0m;
        var fillNotional = checked(fillQuantity * executionPrice);
        AverageFillPrice = Common.MoneyMath.RoundHalfEven(checked(priorNotional + fillNotional) / newFilledQuantity);

        FilledQuantity = newFilledQuantity;
        RemainingReservedAmount = newRemainingReservedAmount;
        Status = isFullFill ? OrderStatus.Filled : OrderStatus.PartiallyFilled;
        UpdatedAt = utcNow;

        return Result.Success();
    }

    public Result<decimal> Cancel(DateTimeOffset utcNow)
    {
        if (Status == OrderStatus.Filled)
        {
            return Error.Conflict(
                "order.already_filled",
                "Order has already been completely filled and cannot be cancelled.");
        }

        if (Status == OrderStatus.Cancelled)
        {
            return Error.Conflict("order.already_cancelled", "Order is already cancelled.");
        }

        if (Status == OrderStatus.Rejected)
        {
            return Error.Conflict("order.already_rejected", "Rejected orders cannot be cancelled.");
        }

        var releasedAmount = RemainingReservedAmount;
        RemainingReservedAmount = 0m;
        Status = OrderStatus.Cancelled;
        UpdatedAt = utcNow;

        return Result.Success(releasedAmount);
    }

    public Result<decimal> Reject(string reason, DateTimeOffset utcNow)
    {
        if (!IsActive)
        {
            return Error.Conflict(
                "order.invalid_state_transition",
                $"Cannot reject order in status '{Status}'.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Error.Validation("order.rejection_reason_required", "Rejection reason is required.");
        }

        var trimmed = reason.Trim();
        RejectionReason = trimmed.Length > 500 ? trimmed[..500] : trimmed;

        var releasedAmount = RemainingReservedAmount;
        RemainingReservedAmount = 0m;
        Status = OrderStatus.Rejected;
        UpdatedAt = utcNow;

        return Result.Success(releasedAmount);
    }

    public static Result<Order> Create(
        Guid accountId,
        Guid instrumentId,
        OrderSide side,
        OrderType type,
        decimal quantity,
        decimal? limitPrice,
        decimal? stopPrice,
        decimal? effectiveCapPrice,
        decimal initialReservedAmount,
        string idempotencyKey,
        DateTimeOffset utcNow,
        int leverage = 5,
        bool reduceOnly = false,
        bool isLiquidation = false,
        decimal? takeProfitPrice = null,
        decimal? stopLossPrice = null,
        Guid? parentOrderId = null,
        Guid? ocoGroupId = null)
    {
        if (accountId == Guid.Empty)
        {
            return Error.Validation("order.account_id_required", "Account ID is required.");
        }

        if (instrumentId == Guid.Empty)
        {
            return Error.Validation("order.instrument_id_required", "Instrument ID is required.");
        }

        if (quantity <= 0m)
        {
            return Error.Validation("order.invalid_quantity", "Order quantity must be greater than zero.");
        }

        if (leverage is < TradingAccount.MinLeverage or > TradingAccount.MaxLeverage)
        {
            return Error.Validation("order.invalid_leverage", $"Leverage must be between {TradingAccount.MinLeverage} and {TradingAccount.MaxLeverage}.");
        }

        if (type == OrderType.Limit && (limitPrice is null || limitPrice <= 0m))
        {
            return Error.Validation("order.limit_price_required", "Limit orders require a positive limit price.");
        }

        if (type is OrderType.StopLoss or OrderType.TakeProfit && (stopPrice is null || stopPrice <= 0m))
        {
            return Error.Validation("order.stop_price_required", "Stop-loss and take-profit orders require a positive trigger price.");
        }

        if (limitPrice is <= 0m)
        {
            return Error.Validation("order.invalid_limit_price", "Limit price must be greater than zero.");
        }

        if (stopPrice is <= 0m)
        {
            return Error.Validation("order.invalid_stop_price", "Stop price must be greater than zero.");
        }

        if (effectiveCapPrice is <= 0m)
        {
            return Error.Validation("order.invalid_cap_price", "Effective cap price must be greater than zero.");
        }

        if (takeProfitPrice is <= 0m)
        {
            return Error.Validation("order.invalid_take_profit_price", "Take-profit price must be greater than zero.");
        }

        if (stopLossPrice is <= 0m)
        {
            return Error.Validation("order.invalid_stop_loss_price", "Stop-loss price must be greater than zero.");
        }

        if (takeProfitPrice.HasValue || stopLossPrice.HasValue)
        {
            if (type is not (OrderType.Market or OrderType.Limit) || reduceOnly || isLiquidation)
            {
                return Error.Validation("order.bracket_not_allowed", "Attached TP/SL levels are only allowed on non-reduce-only Market or Limit entry orders.");
            }

            if (takeProfitPrice.HasValue && stopLossPrice.HasValue)
            {
                if (side == OrderSide.Buy && stopLossPrice.Value >= takeProfitPrice.Value)
                {
                    return Error.Validation("order.invalid_tp_sl_bounds", "For a Long order, Stop-Loss price must be below Take-Profit price.");
                }

                if (side == OrderSide.Sell && takeProfitPrice.Value >= stopLossPrice.Value)
                {
                    return Error.Validation("order.invalid_tp_sl_bounds", "For a Short order, Take-Profit price must be below Stop-Loss price.");
                }
            }
        }

        if (initialReservedAmount < 0m)
        {
            return Error.Validation("order.negative_reserved_amount", "Initial reserved amount cannot be negative.");
        }

        if ((reduceOnly || isLiquidation) && initialReservedAmount != 0m)
        {
            return Error.Validation("order.reduce_only_cannot_reserve", "Reduce-only and liquidation orders cannot reserve order margin.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Trim().Length > 128)
        {
            return Error.Validation("order.invalid_idempotency_key", "Idempotency key must be between 1 and 128 characters.");
        }

        var initialStatus = type is OrderType.StopLoss or OrderType.TakeProfit
            ? OrderStatus.PendingTrigger
            : OrderStatus.Open;

        return Result.Success(new Order(
            Guid.CreateVersion7(),
            accountId,
            instrumentId,
            side,
            type,
            initialStatus,
            quantity,
            limitPrice,
            stopPrice,
            effectiveCapPrice,
            initialReservedAmount,
            leverage,
            reduceOnly,
            isLiquidation,
            idempotencyKey.Trim(),
            utcNow,
            takeProfitPrice,
            stopLossPrice,
            parentOrderId,
            ocoGroupId));
    }
}
