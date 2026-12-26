using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Matching;
using PerpArena.Application.Options;

namespace PerpArena.Infrastructure.Matching;

public sealed class SymbolPartitionedMatchingHost : BackgroundService, IOrderMatchingNotifier, IMarketTickDispatcher
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly MarketDataOptions _options;
    private readonly ILogger<SymbolPartitionedMatchingHost> _logger;
    private readonly ConcurrentDictionary<Guid, Channel<byte>> _instrumentChannels = new();
    private readonly ConcurrentDictionary<Guid, Task> _workerTasks = new();
    private readonly ConcurrentDictionary<Guid, long> _activeGeneration = new();
    private CancellationToken _shutdownToken = CancellationToken.None;

    public SymbolPartitionedMatchingHost(
        IServiceScopeFactory scopeFactory,
        IOptions<MarketDataOptions> options,
        ILogger<SymbolPartitionedMatchingHost> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    public ValueTask NotifyOrderPlacedAsync(Guid instrumentId, CancellationToken cancellationToken = default)
    {
        _activeGeneration.AddOrUpdate(instrumentId, 1, (_, g) => g + 1);
        EnqueueSignal(instrumentId);
        return ValueTask.CompletedTask;
    }

    public ValueTask NotifyTickReceivedAsync(Guid instrumentId, CancellationToken cancellationToken = default)
    {
        // Zero-idle-query gate: skip DB round-trips for symbols with no active orders or open positions.
        if (!_activeGeneration.ContainsKey(instrumentId))
        {
            return ValueTask.CompletedTask;
        }

        EnqueueSignal(instrumentId);
        return ValueTask.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _shutdownToken = stoppingToken;

        if (!_options.EnableMatchingHost)
        {
            _logger.LogInformation("SymbolPartitionedMatchingHost is disabled by configuration.");
            return;
        }

        await RecoverActiveOrdersAsync(stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected on graceful shutdown.
        }
        finally
        {
            foreach (var channel in _instrumentChannels.Values)
            {
                channel.Writer.TryComplete();
            }

            try
            {
                await Task.WhenAll(_workerTasks.Values);
            }
            catch (OperationCanceledException)
            {
                // Expected during host shutdown.
            }
        }
    }

    private async Task RecoverActiveOrdersAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var matchingRepository = scope.ServiceProvider.GetRequiredService<IMatchingRepository>();
            var activeInstrumentIds = await matchingRepository.GetActiveInstrumentIdsWithOrdersOrPositionsAsync(stoppingToken);

            foreach (var instrumentId in activeInstrumentIds)
            {
                _activeGeneration.AddOrUpdate(instrumentId, 1, (_, g) => g + 1);
                EnqueueSignal(instrumentId);
            }

            if (activeInstrumentIds.Count > 0)
            {
                _logger.LogInformation(
                    "Matching host startup recovery enqueued {Count} instruments with active orders or open positions.",
                    activeInstrumentIds.Count);
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            _logger.LogDebug("Database tables not migrated yet during startup recovery; skipping initial scan.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Startup active order recovery encountered an error.");
        }
    }

    private void EnqueueSignal(Guid instrumentId)
    {
        if (!_options.EnableMatchingHost || _shutdownToken.IsCancellationRequested)
        {
            return;
        }

        var channel = _instrumentChannels.GetOrAdd(
            instrumentId,
            _ => Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropWrite
            }));

        _workerTasks.GetOrAdd(instrumentId, id => Task.Run(() => RunSymbolWorkerAsync(id, channel.Reader, _shutdownToken)));
        channel.Writer.TryWrite(1);
    }

    private async Task RunSymbolWorkerAsync(
        Guid instrumentId,
        ChannelReader<byte> reader,
        CancellationToken stoppingToken)
    {
        try
        {
            while (await reader.WaitToReadAsync(stoppingToken))
            {
                while (reader.TryRead(out _))
                {
                    // Drain coalesced wake-up signals so a single fresh cycle handles the latest state.
                }

                try
                {
                    var hasGen = _activeGeneration.TryGetValue(instrumentId, out var genBefore);
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var engine = scope.ServiceProvider.GetRequiredService<IOrderMatchingEngine>();
                    var result = await engine.ProcessInstrumentAsync(instrumentId, stoppingToken);

                    // Deactivate only if generation didn't advance concurrently during processing.
                    if (!result.HasRemainingWork && hasGen)
                    {
                        _activeGeneration.TryRemove(new KeyValuePair<Guid, long>(instrumentId, genBefore));
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Matching worker failed while processing InstrumentId={InstrumentId}.", instrumentId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
    }
}
