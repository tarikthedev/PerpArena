namespace PerpArena.Application.Options;

public sealed class TradingOptions
{
    public const string SectionName = "Trading";

    public decimal InitialVirtualBalance { get; init; } = 100_000m;

    public string DefaultCurrency { get; init; } = "USD";

    public decimal DefaultFeeRate { get; init; } = 0m;

    public int DefaultLeverage { get; init; } = 5;

    public int MaxLeverage { get; init; } = 20;

    public decimal DefaultMaintenanceMarginRate { get; init; } = 0.005m;

    public decimal MarketBuySlippageBuffer { get; init; } = 0.02m;

    public int MarketDataMaxStalenessSeconds { get; init; } = 5;
}
