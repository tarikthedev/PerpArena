using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.MarketData;
using TradeCore.Application.Options;
using TradeCore.Domain.Common;
using TradeCore.Domain.MarketData;

namespace TradeCore.Infrastructure.MarketData;

public sealed class HybridMarketCandleProvider : IMarketCandleProvider, IDisposable
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IClock _clock;
    private readonly MarketDataOptions _options;
    private readonly ILogger<HybridMarketCandleProvider> _logger;
    private readonly ConcurrentDictionary<string, CachedCandles> _cache = new(StringComparer.OrdinalIgnoreCase);

    public HybridMarketCandleProvider(
        IMarketDataProvider marketDataProvider,
        IClock clock,
        IOptions<MarketDataOptions> options,
        ILogger<HybridMarketCandleProvider> logger)
    {
        _marketDataProvider = marketDataProvider;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
        _httpClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    public async Task<(IReadOnlyList<MarketCandleDto> Candles, string Source)> GetCandlesAsync(
        Instrument instrument,
        string interval,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"{instrument.Symbol}:{interval}:{limit}";
        var now = _clock.UtcNow;

        if (_cache.TryGetValue(cacheKey, out var cached) && now - cached.CachedAt < CacheTtl)
        {
            return (cached.Candles, cached.Source);
        }

        IReadOnlyList<MarketCandleDto> candles;
        string source;

        if (string.Equals(_options.Mode, "LiveFutures", StringComparison.OrdinalIgnoreCase))
        {
            var binanceCandles = await TryFetchBinanceFuturesKlinesAsync(instrument, interval, limit, cancellationToken);
            if (binanceCandles is { Count: > 0 })
            {
                candles = binanceCandles;
                source = "Binance Futures";
            }
            else
            {
                candles = GenerateFallbackCandles(instrument, interval, limit, now);
                source = "Fallback";
            }
        }
        else
        {
            candles = GenerateFallbackCandles(instrument, interval, limit, now);
            source = "Manual";
        }

        _cache[cacheKey] = new CachedCandles(candles, source, now);
        return (candles, source);
    }

    private async Task<IReadOnlyList<MarketCandleDto>?> TryFetchBinanceFuturesKlinesAsync(
        Instrument instrument,
        string interval,
        int limit,
        CancellationToken cancellationToken)
    {
        try
        {
            var baseUrl = _options.BinanceFuturesRestBaseUrl.TrimEnd('/');
            var url = $"{baseUrl}/fapi/v1/klines?symbol={Uri.EscapeDataString(instrument.ExternalSymbol)}&interval={Uri.EscapeDataString(interval)}&limit={limit}";

            using var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Binance Futures klines request for {Symbol} ({Interval}) returned HTTP {StatusCode}.",
                    instrument.Symbol,
                    interval,
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var result = new List<MarketCandleDto>(document.RootElement.GetArrayLength());
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() < 6)
                {
                    continue;
                }

                var openTimeMs = entry[0].GetInt64();
                var open = ParseDecimal(entry[1]);
                var high = ParseDecimal(entry[2]);
                var low = ParseDecimal(entry[3]);
                var close = ParseDecimal(entry[4]);
                var volume = ParseDecimal(entry[5]);

                if (open <= 0m || high <= 0m || low <= 0m || close <= 0m)
                {
                    continue;
                }

                var safeHigh = Math.Max(high, Math.Max(open, close));
                var safeLow = Math.Min(low, Math.Min(open, close));

                result.Add(new MarketCandleDto(
                    openTimeMs / 1000L,
                    open,
                    safeHigh,
                    safeLow,
                    close,
                    Math.Max(0m, volume)));
            }

            return result
                .OrderBy(c => c.TimeUnixSeconds)
                .DistinctBy(c => c.TimeUnixSeconds)
                .ToList();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to fetch Binance Futures klines for {Symbol} ({Interval}).",
                instrument.Symbol,
                interval);
            return null;
        }
    }

    private IReadOnlyList<MarketCandleDto> GenerateFallbackCandles(
        Instrument instrument,
        string interval,
        int limit,
        DateTimeOffset now)
    {
        var intervalSeconds = IntervalToSeconds(interval);
        var currentBucket = (now.ToUnixTimeSeconds() / intervalSeconds) * intervalSeconds;

        var latestQuote = _marketDataProvider.GetLatestQuote(instrument.Symbol);
        var anchorPrice = latestQuote is not null && latestQuote.EffectiveMarkPrice > 0m
            ? latestQuote.EffectiveMarkPrice
            : 100m;

        anchorPrice = QuantizePrice(anchorPrice, instrument.TickSize);
        var scaledBps = (int)Math.Clamp(Math.Round(16 * Math.Sqrt(intervalSeconds / 60.0)), 8, 120);

        var closes = new decimal[limit];
        closes[limit - 1] = anchorPrice;
        for (var i = limit - 2; i >= 0; i--)
        {
            var bucketTime = currentBucket - ((long)(limit - 1 - i) * intervalSeconds);
            var rng = CreateDeterministicRandom(instrument.Symbol, interval, bucketTime);
            var pctStep = rng.Next(-scaledBps, scaledBps + 1) / 10_000m;
            closes[i] = QuantizePrice(Math.Max(instrument.TickSize * 10m, closes[i + 1] / (1m + pctStep)), instrument.TickSize);
        }

        var candles = new List<MarketCandleDto>(limit);
        for (var i = 0; i < limit; i++)
        {
            var bucketTime = currentBucket - ((long)(limit - 1 - i) * intervalSeconds);
            var rng = CreateDeterministicRandom(instrument.Symbol, interval, bucketTime);
            var close = closes[i];
            var open = i == 0 ? close : closes[i - 1];
            var bodyHigh = Math.Max(open, close);
            var bodyLow = Math.Min(open, close);
            var high = Math.Max(bodyHigh, QuantizePrice(bodyHigh * (1m + (rng.Next(2, Math.Max(4, scaledBps)) / 10_000m)), instrument.TickSize));
            var low = Math.Min(bodyLow, QuantizePrice(Math.Max(instrument.TickSize, bodyLow * (1m - (rng.Next(2, Math.Max(4, scaledBps)) / 10_000m))), instrument.TickSize));
            var volume = Math.Round(25m * (decimal)(0.5 + (rng.NextDouble() * 1.5)), 4, MidpointRounding.ToEven);
            candles.Add(new MarketCandleDto(bucketTime, open, high, low, close, volume));
        }

        return candles;
    }

    private static Random CreateDeterministicRandom(string symbol, string interval, long bucketTime)
    {
        unchecked
        {
            var hash = 17;
            foreach (var ch in symbol) hash = (hash * 31) + ch;
            foreach (var ch in interval) hash = (hash * 31) + ch;
            hash = (hash * 31) + (int)(bucketTime ^ (bucketTime >> 32));
            return new Random(hash);
        }
    }

    private static decimal QuantizePrice(decimal value, decimal tickSize)
    {
        if (tickSize <= 0m) return MoneyMath.RoundHalfEven(value);
        var ticks = Math.Round(value / tickSize, 0, MidpointRounding.ToEven);
        return Math.Max(tickSize, MoneyMath.RoundHalfEven(ticks * tickSize));
    }

    private static long IntervalToSeconds(string interval) => interval.ToLowerInvariant() switch
    {
        "1m" => 60,
        "5m" => 300,
        "15m" => 900,
        "1h" => 3600,
        "4h" => 14400,
        "1d" => 86400,
        _ => 60
    };

    private static decimal ParseDecimal(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return decimal.TryParse(element.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0m;
        }

        return element.ValueKind == JsonValueKind.Number ? element.GetDecimal() : 0m;
    }

    public void Dispose() => _httpClient.Dispose();

    private sealed record CachedCandles(
        IReadOnlyList<MarketCandleDto> Candles,
        string Source,
        DateTimeOffset CachedAt);
}
