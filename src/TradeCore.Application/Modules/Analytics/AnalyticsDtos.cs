using TradeCore.Application.Modules.Portfolio;

namespace TradeCore.Application.Modules.Analytics;

public sealed record EquityCurvePointDto(
    DateTimeOffset Timestamp,
    decimal Equity,
    decimal ReturnPercent,
    decimal DrawdownPercent);

/// <summary>
/// Strictly privacy-safe performance analytics DTO shared between owner and accepted friends.
/// Never exposes open positions, symbols, sizes, entry prices, leverage, orders, or raw trade lists.
/// </summary>
public sealed record PerformanceAnalyticsDto(
    Guid UserId,
    string Handle,
    bool IsCurrentUser,
    int Rank,
    bool IsInMarket,
    decimal InitialBalance,
    decimal WalletBalance,
    decimal TotalEquity,
    decimal UnrealizedPnl,
    decimal RealizedPnl,
    decimal TotalPnl,
    decimal ReturnPercent,
    int TotalExecutions,
    int ClosedTradesCount,
    int WinningTrades,
    int LosingTrades,
    int BreakevenTrades,
    decimal WinRatePercent,
    decimal? ProfitFactor,
    decimal? PayoffRatio,
    decimal Expectancy,
    decimal AverageWin,
    decimal AverageLoss,
    decimal BestTradePnl,
    decimal WorstTradePnl,
    decimal TopTradeSharePercent,
    decimal MaxDrawdownPercent,
    int MaxWinStreak,
    int MaxLossStreak,
    int LiquidationCount,
    decimal TotalVolume,
    decimal TotalFeesPaid,
    string TraderStyle,
    int ConsistencyScore,
    IReadOnlyList<EquityCurvePointDto> EquityCurve,
    DateTimeOffset ComputedAt);

public sealed record DirectionalStatsDto(
    string Side,
    int ClosedTrades,
    int WinningTrades,
    decimal WinRatePercent,
    decimal NetRealizedPnl,
    decimal Volume);

public sealed record SymbolPerformanceDto(
    string Symbol,
    int TotalExecutions,
    int ClosedTrades,
    int WinningTrades,
    decimal WinRatePercent,
    decimal Volume,
    decimal FeesPaid,
    decimal NetRealizedPnl);

public sealed record MyAnalyticsResponse(
    PerformanceAnalyticsDto Overview,
    DirectionalStatsDto LongStats,
    DirectionalStatsDto ShortStats,
    IReadOnlyList<SymbolPerformanceDto> SymbolBreakdown,
    IReadOnlyList<TradeDto> RecentTrades);
