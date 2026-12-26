using PerpArena.Application.Modules.Orders;

namespace PerpArena.Application.Modules.Portfolio;

public sealed record PositionResponse(
    Guid PositionId,
    Guid InstrumentId,
    string Symbol,
    string InstrumentName,
    string Side,
    decimal NetQuantity,
    decimal AbsoluteQuantity,
    int Leverage,
    decimal InitialMargin,
    decimal MaintenanceMargin,
    decimal AverageEntryPrice,
    decimal? MarkPrice,
    decimal? LiquidationPrice,
    decimal? NotionalValue,
    decimal? UnrealizedPnl,
    decimal? RoePercent,
    decimal CumulativeRealizedPnl,
    bool IsQuoteStaleOrMissing,
    DateTimeOffset UpdatedAt,
    decimal? TakeProfitPrice = null,
    decimal? StopLossPrice = null);

public sealed record PortfolioSummaryResponse(
    Guid AccountId,
    string Currency,
    decimal AvailableBalance,
    decimal ReservedBalance,
    decimal PositionMargin,
    decimal WalletBalance,
    decimal TotalEquity,
    decimal TotalPositionsNotional,
    decimal TotalMaintenanceMargin,
    decimal MarginRatioPercent,
    decimal EffectiveAvailableMargin,
    decimal TotalUnrealizedPnl,
    decimal TotalRealizedPnl,
    int OpenPositionCount,
    bool HasCompleteMarketValuation,
    DateTimeOffset AsOfUtc,
    IReadOnlyList<PositionResponse> OpenPositions);

public sealed record TradeDto(
    Guid Id,
    long SequenceNumber,
    Guid OrderId,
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

public sealed record TradePageResponse(
    IReadOnlyList<TradeDto> Items,
    long? NextBeforeSequence,
    bool HasMore);

public sealed record ClosePositionRequest(
    bool CancelActiveOrders = false,
    decimal? Quantity = null);

public sealed record ClosePositionResponse(
    OrderResponse CloseOrder,
    int CancelledOrdersCount);

public sealed record SetPositionTpSlRequest(
    decimal? TakeProfitPrice = null,
    decimal? StopLossPrice = null);

public sealed record SetPositionTpSlResponse(
    string Symbol,
    OrderResponse? TakeProfitOrder,
    OrderResponse? StopLossOrder,
    int CancelledOrdersCount);

public sealed record PortfolioReconciliationReport(
    Guid AccountId,
    decimal AccountAvailable,
    decimal LedgerAvailableSum,
    decimal AccountReserved,
    decimal LedgerReservedSum,
    decimal AccountPositionMargin,
    decimal LedgerPositionMarginSum,
    decimal ActiveOrdersReservedSum,
    decimal OpenPositionsInitialMarginSum,
    bool LedgerMatchesAccount,
    bool OrderReservesMatchAccount,
    bool PositionMarginMatchesAccount,
    bool IsFullyReconciled);
