namespace TradeCore.Domain.MarketData;

public sealed record MarketQuote(
    string Symbol,
    decimal BidPrice,
    decimal AskPrice,
    decimal AvailableBidVolume,
    decimal AvailableAskVolume,
    DateTimeOffset TimestampUtc,
    decimal? MarkPrice = null,
    decimal? IndexPrice = null,
    decimal? FundingRate = null,
    DateTimeOffset? NextFundingTimeUtc = null,
    decimal? QuoteVolume24h = null,
    decimal? PriceChangePercent24h = null)
{
    public decimal EffectiveMarkPrice =>
        MarkPrice is > 0m ? MarkPrice.Value : (BidPrice + AskPrice) / 2m;

    public bool IsStale(DateTimeOffset utcNow, TimeSpan maxAge) =>
        utcNow - TimestampUtc > maxAge;
}
