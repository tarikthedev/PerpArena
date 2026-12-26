using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Options;
using PerpArena.Domain.MarketData;

namespace PerpArena.Infrastructure.MarketData;

public sealed class BinanceWebSocketMarketDataFeed : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IMarketTickDispatcher _tickDispatcher;
    private readonly IClock _clock;
    private readonly MarketDataOptions _options;
    private readonly ILogger<BinanceWebSocketMarketDataFeed> _logger;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastDispatchByInstrument = new();

    public BinanceWebSocketMarketDataFeed(
        IServiceScopeFactory scopeFactory,
        IMarketDataProvider marketDataProvider,
        IMarketTickDispatcher tickDispatcher,
        IClock clock,
        IOptions<MarketDataOptions> options,
        ILogger<BinanceWebSocketMarketDataFeed> logger)
    {
        _scopeFactory = scopeFactory;
        _marketDataProvider = marketDataProvider;
        _tickDispatcher = tickDispatcher;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!string.Equals(_options.Mode, "LiveFutures", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Binance USD-M Futures WebSocket feed disabled because MarketData:Mode is '{Mode}'.", _options.Mode);
            return;
        }

        // Refresh 24h volume & % change rankings immediately and every 60s in parallel.
        var tickerLoopTask = Refresh24hTickersLoopAsync(stoppingToken);

        var backoffSeconds = 1;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var symbolMap = await LoadPerpetualInstrumentMapAsync(stoppingToken);
                if (symbolMap.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                await StreamQuotesAsync(symbolMap, stoppingToken);
                backoffSeconds = 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                _logger.LogDebug("Database tables not migrated yet; retrying Binance Futures feed shortly.");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Binance Futures WebSocket stream interrupted; reconnecting in {BackoffSeconds}s.", backoffSeconds);
                await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), stoppingToken);
                backoffSeconds = Math.Min(backoffSeconds * 2, 30);
            }
        }

        try
        {
            await tickerLoopTask;
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }

    private async Task Refresh24hTickersLoopAsync(CancellationToken stoppingToken)
    {
        using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        Dictionary<string, Instrument>? cachedSymbolMap = null;
        var lastLoadedAt = DateTimeOffset.MinValue;
        var reloadInterval = TimeSpan.FromMinutes(10);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = _clock.UtcNow;
                if (cachedSymbolMap is null || cachedSymbolMap.Count == 0 || now - lastLoadedAt >= reloadInterval)
                {
                    cachedSymbolMap = await LoadPerpetualInstrumentMapAsync(stoppingToken);
                    lastLoadedAt = now;
                }

                var symbolMap = cachedSymbolMap;
                if (symbolMap.Count > 0)
                {
                    var baseUrl = _options.BinanceFuturesRestBaseUrl.TrimEnd('/');
                    using var response = await httpClient.GetAsync($"{baseUrl}/fapi/v1/ticker/24hr", stoppingToken);
                    if (response.IsSuccessStatusCode)
                    {
                        await using var stream = await response.Content.ReadAsStreamAsync(stoppingToken);
                        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: stoppingToken);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            var updated = 0;
                            foreach (var item in doc.RootElement.EnumerateArray())
                            {
                                if (!item.TryGetProperty("symbol", out var symProp) || symProp.ValueKind != JsonValueKind.String)
                                {
                                    continue;
                                }

                                var extSymbol = symProp.GetString();
                                if (extSymbol is null || !symbolMap.TryGetValue(extSymbol, out var inst))
                                {
                                    continue;
                                }

                                if (TryReadDecimal(item, "quoteVolume", out var quoteVol) &&
                                    TryReadDecimal(item, "priceChangePercent", out var pctChange))
                                {
                                    _marketDataProvider.UpdateTicker24h(inst.Symbol, quoteVol, pctChange);
                                    updated++;
                                }
                            }

                            _logger.LogDebug("Updated 24h volume and change stats for {Count} Binance Futures contracts.", updated);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                continue;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to refresh Binance Futures 24h ticker volume stats.");
            }

            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }

    private static bool TryReadDecimal(JsonElement element, string propertyName, out decimal value)
    {
        value = 0m;
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return decimal.TryParse(
            prop.GetString(),
            NumberStyles.Number | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out value);
    }

    private async Task<Dictionary<string, Instrument>> LoadPerpetualInstrumentMapAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IInstrumentRepository>();
        var instruments = await repo.GetAllActiveAsync(cancellationToken);

        return instruments
            .Where(i => i.AssetType == AssetType.Perpetual)
            .ToDictionary(i => i.ExternalSymbol.Trim().ToUpperInvariant(), i => i, StringComparer.OrdinalIgnoreCase);
    }

    private async Task StreamQuotesAsync(
        IReadOnlyDictionary<string, Instrument> symbolMap,
        CancellationToken stoppingToken)
    {
        var streamList = symbolMap.Keys
            .SelectMany(s =>
            {
                var lower = s.ToLowerInvariant();
                return new[] { $"{lower}@bookTicker", $"{lower}@markPrice@1s" };
            });

        var streams = string.Join("/", streamList);
        var baseUrl = _options.BinanceFuturesWebSocketBaseUrl.TrimEnd('/');
        var uri = new Uri($"{baseUrl}/stream?streams={streams}");

        using var webSocket = new ClientWebSocket();
        await webSocket.ConnectAsync(uri, stoppingToken);
        _logger.LogInformation(
            "Connected to Binance USD-M Futures live stream (bookTicker + markPrice@1s) for {Count} perpetual contracts.",
            symbolMap.Count);

        var receiveBuffer = new byte[8192];
        using var messageStream = new MemoryStream();
        var throttleWindow = TimeSpan.FromMilliseconds(Math.Max(0, _options.TickDispatchThrottleMs));

        while (webSocket.State == WebSocketState.Open && !stoppingToken.IsCancellationRequested)
        {
            messageStream.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await webSocket.ReceiveAsync(receiveBuffer, stoppingToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", stoppingToken);
                    return;
                }

                messageStream.Write(receiveBuffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text)
            {
                continue;
            }

            var span = messageStream.GetBuffer().AsSpan(0, (int)messageStream.Length);
            var now = _clock.UtcNow;

            if (BinanceBookTickerParser.TryParseMarkPrice(span, out var markUpdate) && markUpdate is not null)
            {
                if (symbolMap.TryGetValue(markUpdate.ExternalSymbol, out var markInstrument))
                {
                    _marketDataProvider.UpdateMarkPrice(
                        markInstrument.Symbol,
                        markUpdate.MarkPrice,
                        markUpdate.IndexPrice,
                        markUpdate.FundingRate,
                        markUpdate.NextFundingTimeUtc,
                        now);

                    if (ShouldDispatchTick(markInstrument.Id, now, throttleWindow))
                    {
                        await _tickDispatcher.NotifyTickReceivedAsync(markInstrument.Id, stoppingToken);
                    }
                }

                continue;
            }

            if (BinanceBookTickerParser.TryParse(span, out var ticker) && ticker is not null)
            {
                if (!symbolMap.TryGetValue(ticker.ExternalSymbol, out var instrument))
                {
                    continue;
                }

                var quote = new MarketQuote(
                    instrument.Symbol,
                    ticker.BidPrice,
                    ticker.AskPrice,
                    ticker.BidQuantity,
                    ticker.AskQuantity,
                    now);

                _marketDataProvider.UpdateQuote(quote);

                if (ShouldDispatchTick(instrument.Id, now, throttleWindow))
                {
                    await _tickDispatcher.NotifyTickReceivedAsync(instrument.Id, stoppingToken);
                }
            }
        }
    }

    private bool ShouldDispatchTick(Guid instrumentId, DateTimeOffset now, TimeSpan throttleWindow)
    {
        if (throttleWindow <= TimeSpan.Zero)
        {
            return true;
        }

        if (_lastDispatchByInstrument.TryGetValue(instrumentId, out var last) && now - last < throttleWindow)
        {
            return false;
        }

        _lastDispatchByInstrument[instrumentId] = now;
        return true;
    }
}
