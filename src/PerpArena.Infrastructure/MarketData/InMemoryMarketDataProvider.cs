using System.Collections.Concurrent;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;

namespace PerpArena.Infrastructure.MarketData;

public sealed class InMemoryMarketDataProvider : IMarketDataProvider
{
    private readonly ConcurrentDictionary<string, QuoteState> _quotes =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Ticker24h> _tickers24h =
        new(StringComparer.OrdinalIgnoreCase);

    private long _nextSequence;

    public event Action<MarketQuote>? QuoteUpdated;

    public MarketQuote? GetLatestQuote(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        return _quotes.TryGetValue(symbol.Trim().ToUpperInvariant(), out var state)
            ? state.Quote
            : null;
    }

    public QuoteSnapshot? GetQuoteSnapshot(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        if (!_quotes.TryGetValue(symbol.Trim().ToUpperInvariant(), out var state))
        {
            return null;
        }

        lock (state.Sync)
        {
            return new QuoteSnapshot(state.Quote, state.Sequence, state.RemainingBidVolume, state.RemainingAskVolume);
        }
    }

    public IReadOnlyDictionary<string, MarketQuote> GetAllLatestQuotes() =>
        _quotes.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Quote, StringComparer.OrdinalIgnoreCase);

    public void UpdateQuote(MarketQuote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        var normalizedSymbol = quote.Symbol.Trim().ToUpperInvariant();
        var sequence = Interlocked.Increment(ref _nextSequence);
        var ticker = _tickers24h.GetValueOrDefault(normalizedSymbol);

        MarketQuote publishedQuote = quote with
        {
            Symbol = normalizedSymbol,
            QuoteVolume24h = quote.QuoteVolume24h ?? ticker?.QuoteVolume24h,
            PriceChangePercent24h = quote.PriceChangePercent24h ?? ticker?.PriceChangePercent24h
        };

        _quotes.AddOrUpdate(
            normalizedSymbol,
            _ => new QuoteState(publishedQuote, sequence),
            (_, existing) =>
            {
                lock (existing.Sync)
                {
                    publishedQuote = publishedQuote with
                    {
                        MarkPrice = publishedQuote.MarkPrice ?? existing.Quote.MarkPrice,
                        IndexPrice = publishedQuote.IndexPrice ?? existing.Quote.IndexPrice,
                        FundingRate = publishedQuote.FundingRate ?? existing.Quote.FundingRate,
                        NextFundingTimeUtc = publishedQuote.NextFundingTimeUtc ?? existing.Quote.NextFundingTimeUtc,
                        QuoteVolume24h = publishedQuote.QuoteVolume24h ?? existing.Quote.QuoteVolume24h,
                        PriceChangePercent24h = publishedQuote.PriceChangePercent24h ?? existing.Quote.PriceChangePercent24h
                    };

                    existing.Quote = publishedQuote;
                    existing.Sequence = sequence;
                    existing.RemainingBidVolume = publishedQuote.AvailableBidVolume;
                    existing.RemainingAskVolume = publishedQuote.AvailableAskVolume;
                    return existing;
                }
            });

        QuoteUpdated?.Invoke(publishedQuote);
    }

    public void UpdateMarkPrice(
        string symbol,
        decimal markPrice,
        decimal indexPrice,
        decimal fundingRate,
        DateTimeOffset nextFundingTimeUtc,
        DateTimeOffset timestampUtc)
    {
        if (string.IsNullOrWhiteSpace(symbol) || markPrice <= 0m)
        {
            return;
        }

        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        MarketQuote? published = null;

        if (_quotes.TryGetValue(normalizedSymbol, out var existing))
        {
            lock (existing.Sync)
            {
                published = existing.Quote with
                {
                    MarkPrice = markPrice,
                    IndexPrice = indexPrice > 0m ? indexPrice : existing.Quote.IndexPrice,
                    FundingRate = fundingRate,
                    NextFundingTimeUtc = nextFundingTimeUtc,
                    TimestampUtc = timestampUtc > existing.Quote.TimestampUtc ? timestampUtc : existing.Quote.TimestampUtc
                };
                existing.Quote = published;
            }
        }

        if (published is not null)
        {
            QuoteUpdated?.Invoke(published);
        }
    }

    public void UpdateTicker24h(string symbol, decimal quoteVolume24h, decimal priceChangePercent24h)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return;
        }

        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        _tickers24h[normalizedSymbol] = new Ticker24h(quoteVolume24h, priceChangePercent24h);

        MarketQuote? published = null;
        if (_quotes.TryGetValue(normalizedSymbol, out var existing))
        {
            lock (existing.Sync)
            {
                published = existing.Quote with
                {
                    QuoteVolume24h = quoteVolume24h,
                    PriceChangePercent24h = priceChangePercent24h
                };
                existing.Quote = published;
            }
        }

        if (published is not null)
        {
            QuoteUpdated?.Invoke(published);
        }
    }

    public bool TryConsumeLiquidity(string symbol, long expectedSequence, OrderSide side, decimal quantity)
    {
        if (string.IsNullOrWhiteSpace(symbol) || quantity <= 0m)
        {
            return false;
        }

        if (!_quotes.TryGetValue(symbol.Trim().ToUpperInvariant(), out var state))
        {
            return false;
        }

        lock (state.Sync)
        {
            // If a newer live market tick arrived while the ACID fill transaction was in flight,
            // do not roll back an already-settled fill against the superseded snapshot.
            if (state.Sequence > expectedSequence)
            {
                return true;
            }

            if (state.Sequence != expectedSequence)
            {
                return false;
            }

            if (side == OrderSide.Buy)
            {
                if (state.RemainingAskVolume < quantity)
                {
                    return false;
                }

                state.RemainingAskVolume -= quantity;
                return true;
            }

            if (state.RemainingBidVolume < quantity)
            {
                return false;
            }

            state.RemainingBidVolume -= quantity;
            return true;
        }
    }

    private sealed record Ticker24h(decimal QuoteVolume24h, decimal PriceChangePercent24h);

    private sealed class QuoteState
    {
        public QuoteState(MarketQuote quote, long sequence)
        {
            Quote = quote;
            Sequence = sequence;
            RemainingBidVolume = quote.AvailableBidVolume;
            RemainingAskVolume = quote.AvailableAskVolume;
        }

        public object Sync { get; } = new();

        public MarketQuote Quote { get; set; }

        public long Sequence { get; set; }

        public decimal RemainingBidVolume { get; set; }

        public decimal RemainingAskVolume { get; set; }
    }
}
