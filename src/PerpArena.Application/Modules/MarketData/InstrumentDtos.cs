namespace PerpArena.Application.Modules.MarketData;

public sealed record MarketQuoteDto(
    string Symbol,
    decimal BidPrice,
    decimal AskPrice,
    decimal AvailableBidVolume,
    decimal AvailableAskVolume,
    DateTimeOffset TimestampUtc,
    decimal MarkPrice,
    decimal? IndexPrice,
    decimal? FundingRate,
    DateTimeOffset? NextFundingTimeUtc,
    decimal? QuoteVolume24h = null,
    decimal? PriceChangePercent24h = null);

public sealed record InstrumentResponse(
    Guid Id,
    string Symbol,
    string ExternalSymbol,
    string Name,
    string AssetType,
    string QuoteCurrency,
    decimal TickSize,
    decimal LotSize,
    decimal MinQuantity,
    decimal MaxQuantity,
    decimal FeeRate,
    int MaxLeverage,
    decimal MaintenanceMarginRate,
    bool IsActive,
    MarketQuoteDto? LatestQuote);

public sealed record MarketCandleDto(
    long TimeUnixSeconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume);

public sealed record InstrumentCandlesResponse(
    string Symbol,
    string Interval,
    string Source,
    IReadOnlyList<MarketCandleDto> Candles);
