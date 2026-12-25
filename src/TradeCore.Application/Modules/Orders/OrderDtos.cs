using TradeCore.Domain.Orders;

namespace TradeCore.Application.Modules.Orders;

public sealed record PlaceOrderRequest(
    string Symbol,
    OrderSide Side,
    OrderType Type,
    decimal Quantity,
    decimal? LimitPrice = null,
    decimal? StopPrice = null,
    int? Leverage = null,
    bool ReduceOnly = false);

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
    DateTimeOffset UpdatedAt);

public sealed record OrderPageResponse(
    IReadOnlyList<OrderResponse> Items,
    long? NextBeforeSequence,
    bool HasMore);

public sealed record IdempotentCommandResult<T>(
    T Payload,
    int StatusCode,
    bool IsReplayed);
