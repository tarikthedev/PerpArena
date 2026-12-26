using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.MarketData;

namespace PerpArena.Infrastructure.MarketData;

public sealed class MarketQuoteBroadcastWorker : BackgroundService
{
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IRealtimeEventPublisher _publisher;
    private readonly ILogger<MarketQuoteBroadcastWorker> _logger;
    private readonly Channel<MarketQuote> _channel = Channel.CreateBounded<MarketQuote>(new BoundedChannelOptions(1024)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropOldest
    });

    public MarketQuoteBroadcastWorker(
        IMarketDataProvider marketDataProvider,
        IRealtimeEventPublisher publisher,
        ILogger<MarketQuoteBroadcastWorker> logger)
    {
        _marketDataProvider = marketDataProvider;
        _publisher = publisher;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _marketDataProvider.QuoteUpdated += OnQuoteUpdated;
        try
        {
            await foreach (var quote in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await _publisher.PublishMarketQuoteAsync(quote, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to broadcast market quote for {Symbol}.", quote.Symbol);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected on graceful shutdown.
        }
        finally
        {
            _marketDataProvider.QuoteUpdated -= OnQuoteUpdated;
        }
    }

    private void OnQuoteUpdated(MarketQuote quote) => _channel.Writer.TryWrite(quote);
}
