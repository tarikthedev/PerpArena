using TradeCore.Application.Abstractions;
using TradeCore.Domain.Common;
using TradeCore.Domain.MarketData;

namespace TradeCore.Application.Modules.MarketData;

public sealed class InstrumentService : IInstrumentService
{
    private static readonly HashSet<string> SupportedIntervals = new(StringComparer.OrdinalIgnoreCase)
    {
        "1m", "5m", "15m", "1h", "4h", "1d"
    };

    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IMarketCandleProvider _marketCandleProvider;

    public InstrumentService(
        IInstrumentRepository instrumentRepository,
        IMarketDataProvider marketDataProvider,
        IMarketCandleProvider marketCandleProvider)
    {
        _instrumentRepository = instrumentRepository;
        _marketDataProvider = marketDataProvider;
        _marketCandleProvider = marketCandleProvider;
    }

    public async Task<Result<IReadOnlyList<InstrumentResponse>>> GetAllActiveAsync(
        CancellationToken cancellationToken = default)
    {
        var instruments = await _instrumentRepository.GetAllActiveAsync(cancellationToken);
        var quotes = _marketDataProvider.GetAllLatestQuotes();

        var items = instruments
            .Select(i => ToResponse(i, quotes.GetValueOrDefault(i.Symbol)))
            .OrderByDescending(r => r.LatestQuote?.QuoteVolume24h ?? -1m)
            .ThenBy(r => r.Id)
            .ToList();

        return Result.Success<IReadOnlyList<InstrumentResponse>>(items);
    }

    public async Task<Result<InstrumentResponse>> GetBySymbolAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return Error.Validation("instrument.symbol_required", "Symbol is required.");
        }

        var normalized = symbol.Trim().ToUpperInvariant();
        var instrument = await _instrumentRepository.GetBySymbolAsync(normalized, cancellationToken);
        if (instrument is null)
        {
            return Error.NotFound("instrument.not_found", $"Instrument '{normalized}' was not found.");
        }

        var quote = _marketDataProvider.GetLatestQuote(instrument.Symbol);
        return Result.Success(ToResponse(instrument, quote));
    }

    public async Task<Result<InstrumentCandlesResponse>> GetCandlesAsync(
        string symbol,
        string interval,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return Error.Validation("instrument.symbol_required", "Symbol is required.");
        }

        var normalizedInterval = (interval ?? string.Empty).Trim().ToLowerInvariant();
        if (!SupportedIntervals.Contains(normalizedInterval))
        {
            return Error.Validation(
                "instrument.invalid_interval",
                $"Unsupported interval '{interval}'. Supported intervals: 1m, 5m, 15m, 1h, 4h, 1d.");
        }

        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        var instrument = await _instrumentRepository.GetBySymbolAsync(normalizedSymbol, cancellationToken);
        if (instrument is null)
        {
            return Error.NotFound("instrument.not_found", $"Instrument '{normalizedSymbol}' was not found.");
        }

        var clampedLimit = Math.Clamp(limit, 10, 500);
        var (candles, source) = await _marketCandleProvider.GetCandlesAsync(
            instrument,
            normalizedInterval,
            clampedLimit,
            cancellationToken);

        return Result.Success(new InstrumentCandlesResponse(
            instrument.Symbol,
            normalizedInterval,
            source,
            candles));
    }

    private static InstrumentResponse ToResponse(Instrument instrument, MarketQuote? quote) =>
        new(
            instrument.Id,
            instrument.Symbol,
            instrument.ExternalSymbol,
            instrument.Name,
            instrument.AssetType.ToString(),
            instrument.QuoteCurrency,
            instrument.TickSize,
            instrument.LotSize,
            instrument.MinQuantity,
            instrument.MaxQuantity,
            instrument.FeeRate,
            instrument.MaxLeverage,
            instrument.MaintenanceMarginRate,
            instrument.IsActive,
            quote is null
                ? null
                : new MarketQuoteDto(
                    quote.Symbol,
                    quote.BidPrice,
                    quote.AskPrice,
                    quote.AvailableBidVolume,
                    quote.AvailableAskVolume,
                    quote.TimestampUtc,
                    quote.EffectiveMarkPrice,
                    quote.IndexPrice,
                    quote.FundingRate,
                    quote.NextFundingTimeUtc,
                    quote.QuoteVolume24h,
                    quote.PriceChangePercent24h));
}
