namespace TradeCore.Application.Events;

public static class TradingEventTypes
{
    public const string OrderUpdated = "OrderUpdated";
    public const string TradeExecuted = "TradeExecuted";
    public const string BalanceUpdated = "BalanceUpdated";
    public const string PositionUpdated = "PositionUpdated";
    public const string AccountLiquidated = "AccountLiquidated";
    public const string LeaderboardUpdated = "LeaderboardUpdated";
}

public static class EventGroups
{
    public static string Account(Guid accountId) => $"account:{accountId:D}";
}

public sealed record OrderUpdatedEvent(
    Guid OrderId,
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    string Side,
    string Type,
    string Status,
    decimal Quantity,
    decimal FilledQuantity,
    decimal RemainingQuantity,
    int Leverage,
    bool ReduceOnly,
    bool IsLiquidation,
    decimal? AverageFillPrice,
    string? RejectionReason,
    DateTimeOffset UpdatedAt);

public sealed record TradeExecutedEvent(
    Guid TradeId,
    Guid OrderId,
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    string Side,
    decimal ExecutionPrice,
    decimal Quantity,
    decimal GrossAmount,
    decimal FeeAmount,
    decimal RealizedPnl,
    bool IsLiquidation,
    DateTimeOffset ExecutedAt);

public sealed record BalanceUpdatedEvent(
    Guid AccountId,
    string Currency,
    decimal AvailableBalance,
    decimal ReservedBalance,
    decimal PositionMargin,
    decimal TotalBalance,
    DateTimeOffset UpdatedAt);

public sealed record PositionUpdatedEvent(
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    string Side,
    decimal NetQuantity,
    decimal AbsoluteQuantity,
    int Leverage,
    decimal InitialMargin,
    decimal AverageEntryPrice,
    decimal CumulativeRealizedPnl,
    DateTimeOffset UpdatedAt);

public sealed record AccountLiquidatedEvent(
    Guid AccountId,
    int PositionsClosedCount,
    int OrdersCancelledCount,
    decimal TotalRealizedPnl,
    decimal InsuranceFundAbsorption,
    decimal RemainingWalletBalance,
    DateTimeOffset LiquidatedAt);
