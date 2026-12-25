using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;

namespace TradeCore.Application.Abstractions;

public sealed record QuoteSnapshot(
    MarketQuote Quote,
    long Sequence,
    decimal RemainingBidVolume,
    decimal RemainingAskVolume);

public interface IMarketDataProvider
{
    event Action<MarketQuote>? QuoteUpdated;

    MarketQuote? GetLatestQuote(string symbol);

    QuoteSnapshot? GetQuoteSnapshot(string symbol);

    IReadOnlyDictionary<string, MarketQuote> GetAllLatestQuotes();

    void UpdateQuote(MarketQuote quote);

    void UpdateMarkPrice(
        string symbol,
        decimal markPrice,
        decimal indexPrice,
        decimal fundingRate,
        DateTimeOffset nextFundingTimeUtc,
        DateTimeOffset timestampUtc);

    void UpdateTicker24h(
        string symbol,
        decimal quoteVolume24h,
        decimal priceChangePercent24h);

    /// <summary>
    /// Atomically reserves liquidity from the specified quote sequence so the same tick
    /// liquidity can never be double-filled across repeated matching cycles.
    /// </summary>
    bool TryConsumeLiquidity(string symbol, long expectedSequence, OrderSide side, decimal quantity);
}
