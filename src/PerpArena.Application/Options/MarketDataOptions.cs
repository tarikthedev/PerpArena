namespace PerpArena.Application.Options;

public sealed class MarketDataOptions
{
    public const string SectionName = "MarketData";

    /// <summary>
    /// Supported modes: "LiveFutures" (Binance USD-M Perpetual Futures WS/REST), "Manual" (test injection only).
    /// </summary>
    public string Mode { get; init; } = "LiveFutures";

    public string BinanceFuturesWebSocketBaseUrl { get; init; } = "wss://fstream.binance.com";

    public string BinanceFuturesRestBaseUrl { get; init; } = "https://fapi.binance.com";

    public int TickDispatchThrottleMs { get; init; } = 250;

    public bool EnableMatchingHost { get; init; } = true;
}
