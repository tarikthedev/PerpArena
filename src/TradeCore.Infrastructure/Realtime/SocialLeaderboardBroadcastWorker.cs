using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Events;
using TradeCore.Application.Modules.Social;
using TradeCore.Application.Options;
using TradeCore.Domain.MarketData;

namespace TradeCore.Infrastructure.Realtime;

public sealed class SocialLeaderboardBroadcastWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(1500);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly ISocialPresenceTracker _presenceTracker;
    private readonly IRealtimeEventPublisher _publisher;
    private readonly OutboxOptions _outboxOptions;
    private readonly ILogger<SocialLeaderboardBroadcastWorker> _logger;
    private int _isDirty;

    public SocialLeaderboardBroadcastWorker(
        IServiceScopeFactory scopeFactory,
        IMarketDataProvider marketDataProvider,
        ISocialPresenceTracker presenceTracker,
        IRealtimeEventPublisher publisher,
        IOptions<OutboxOptions> outboxOptions,
        ILogger<SocialLeaderboardBroadcastWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _marketDataProvider = marketDataProvider;
        _presenceTracker = presenceTracker;
        _publisher = publisher;
        _outboxOptions = outboxOptions.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_outboxOptions.Enabled)
        {
            return;
        }

        void OnQuoteUpdated(MarketQuote _) => Interlocked.Exchange(ref _isDirty, 1);
        _marketDataProvider.QuoteUpdated += OnQuoteUpdated;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(Interval, stoppingToken);

                if (Interlocked.Exchange(ref _isDirty, 0) == 0)
                {
                    continue;
                }

                var connected = _presenceTracker.GetConnectedUsers();
                if (connected.Count == 0)
                {
                    continue;
                }

                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var socialService = scope.ServiceProvider.GetRequiredService<ISocialService>();

                    foreach (var (accountId, userId) in connected)
                    {
                        var entries = await socialService.ComputeLeaderboardForUserAsync(userId, stoppingToken);
                        if (entries.Count == 0) continue;

                        await _publisher.PublishLeaderboardAsync(
                            EventGroups.Account(accountId),
                            entries,
                            stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Live leaderboard broadcast iteration failed.");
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
}
