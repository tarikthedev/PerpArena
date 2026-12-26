using PerpArena.Domain.Orders;

namespace PerpArena.Application.Modules.Orders;

public sealed record PlaceOrderRequest(
    string Symbol,
    OrderSide Side,
    OrderType Type,
    decimal Quantity,
    decimal? LimitPrice = null,
    decimal? StopPrice = null,
    int? Leverage = null,
    bool ReduceOnly = false,
    decimal? TakeProfitPrice = null,
    decimal? StopLossPrice = null);

public sealed record OrderResponse(
    Guid Id,
    long SequenceNumber,
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    string Side,
    string Type,
    string Status,
    decimal Quantity,
    decimal FilledQuantity,
    decimal RemainingQuantity,
    decimal? LimitPrice,
    decimal? StopPrice,
    decimal? EffectiveCapPrice,
    decimal InitialReservedAmount,
    decimal RemainingReservedAmount,
    int Leverage,
    bool ReduceOnly,
    bool IsLiquidation,
    decimal? AverageFillPrice,
    string? RejectionReason,
    DateTimeOffset? TriggeredAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    decimal? TakeProfitPrice = null,
    decimal? StopLossPrice = null,
    Guid? ParentOrderId = null,
    Guid? OcoGroupId = null);

public sealed record OrderPageResponse(
    IReadOnlyList<OrderResponse> Items,
    long? NextBeforeSequence,
    bool HasMore);

public sealed record IdempotentCommandResult<T>(
    T Payload,
    int StatusCode,
    bool IsReplayed);
