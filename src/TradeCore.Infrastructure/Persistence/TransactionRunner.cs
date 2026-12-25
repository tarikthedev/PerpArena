using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TradeCore.Application.Abstractions;
using TradeCore.Domain.Common;
using TradeCore.Infrastructure.Persistence.Entities;

namespace TradeCore.Infrastructure.Persistence;

public sealed class TransactionRunner : ITransactionRunner
{
    private const int MaxDeadlockRetries = 3;
    private const string LockTimeoutSql = "SET LOCAL lock_timeout = '5000ms';";

    private readonly TradeCoreDbContext _dbContext;
    private readonly IOutboxWakeupSignal _outboxWakeupSignal;

    public TransactionRunner(TradeCoreDbContext dbContext, IOutboxWakeupSignal outboxWakeupSignal)
    {
        _dbContext = dbContext;
        _outboxWakeupSignal = outboxWakeupSignal;
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext.Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        for (var attempt = 1; ; attempt++)
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

            try
            {
                await _dbContext.Database.ExecuteSqlRawAsync(LockTimeoutSql, cancellationToken);

                var result = await operation(cancellationToken);

                if (result is Result { IsFailure: true })
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return result;
                }

                // Detect pending outbox messages before Commit clears tracked state.
                var hasPendingOutbox = _dbContext.ChangeTracker
                    .Entries<OutboxMessage>()
                    .Any(e => e.State is EntityState.Added or EntityState.Unchanged && e.Entity.ProcessedAt == null);

                await transaction.CommitAsync(cancellationToken);

                // Wake the outbox dispatcher ONLY after the database commit has succeeded.
                if (hasPendingOutbox)
                {
                    _outboxWakeupSignal.Signal();
                }

                return result;
            }
            catch (Exception ex) when (attempt < MaxDeadlockRetries && IsDeadlock(ex))
            {
                await transaction.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();

                var jitterMs = Random.Shared.Next(5, 20);
                await Task.Delay((attempt * 25) + jitterMs, cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        }
    }

    private static bool IsDeadlock(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected };
}
