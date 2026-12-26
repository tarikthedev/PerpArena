using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Options;

namespace PerpArena.Infrastructure.Persistence.Outbox;

public sealed class OutboxDispatcherWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOutboxWakeupSignal _wakeupSignal;
    private readonly IRealtimeEventPublisher _publisher;
    private readonly IClock _clock;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxDispatcherWorker> _logger;

    public OutboxDispatcherWorker(
        IServiceScopeFactory scopeFactory,
        IOutboxWakeupSignal wakeupSignal,
        IRealtimeEventPublisher publisher,
        IClock clock,
        IOptions<OutboxOptions> options,
        ILogger<OutboxDispatcherWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _wakeupSignal = wakeupSignal;
        _publisher = publisher;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("OutboxDispatcherWorker is disabled by configuration.");
            return;
        }

        var pollInterval = TimeSpan.FromMilliseconds(Math.Max(50, _options.PollIntervalMs));

        while (!stoppingToken.IsCancellationRequested)
        {
            var processedCount = 0;
            try
            {
                processedCount = await DispatchBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                _logger.LogDebug("Database tables not migrated yet; retrying outbox dispatcher shortly.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while dispatching outbox batch.");
            }

            // Drain immediately when a full batch was read; otherwise sleep until signaled or poll interval elapses.
            if (processedCount < _options.BatchSize)
            {
                await _wakeupSignal.WaitAsync(pollInterval, stoppingToken);
            }
        }
    }

    private async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var maxRetries = _options.MaxRetries;
        var batchSize = Math.Max(1, _options.BatchSize);

        var messages = await dbContext.OutboxMessages
            .FromSqlInterpolated(
                $"""
                SELECT * FROM outbox_messages
                WHERE processed_at IS NULL AND retry_count < {maxRetries}
                ORDER BY sequence_number ASC
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        if (messages.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        foreach (var message in messages)
        {
            try
            {
                await _publisher.PublishAccountEventAsync(
                    message.TargetGroup,
                    message.EventType,
                    message.SequenceNumber,
                    message.Payload,
                    cancellationToken);

                message.ProcessedAt = _clock.UtcNow;
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.RetryCount++;
                message.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;

                if (message.RetryCount >= maxRetries)
                {
                    _logger.LogError(
                        ex,
                        "Outbox message {MessageId} ({EventType}, Seq={Sequence}) exhausted max retries ({MaxRetries}).",
                        message.Id,
                        message.EventType,
                        message.SequenceNumber,
                        maxRetries);
                }
                else
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to dispatch outbox message {MessageId} ({EventType}, Seq={Sequence}). RetryCount={RetryCount}.",
                        message.Id,
                        message.EventType,
                        message.SequenceNumber,
                        message.RetryCount);
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
    }
}
