using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Infrastructure.Persistence.Locking;

public sealed class PostgresRowLocker : IRowLocker
{
    private readonly PerpArenaDbContext _dbContext;

    public PostgresRowLocker(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<TradingAccount?> LockAccountAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();
        DetachIfTracked<TradingAccount>(a => a.Id == accountId);

        return await _dbContext.TradingAccounts
            .FromSqlInterpolated($"SELECT *, xmin FROM trading_accounts WHERE id = {accountId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<Position?> LockPositionAsync(
        Guid accountId,
        Guid instrumentId,
        CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();
        DetachIfTracked<Position>(p => p.AccountId == accountId && p.InstrumentId == instrumentId);

        return await _dbContext.Positions
            .FromSqlInterpolated(
                $"SELECT *, xmin FROM positions WHERE account_id = {accountId} AND instrument_id = {instrumentId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Position>> LockAllAccountPositionsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();
        DetachIfTracked<Position>(p => p.AccountId == accountId);

        return await _dbContext.Positions
            .FromSqlInterpolated(
                $"SELECT *, xmin FROM positions WHERE account_id = {accountId} ORDER BY instrument_id ASC FOR UPDATE")
            .ToListAsync(cancellationToken);
    }

    public async Task<Order?> LockOrderAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();
        DetachIfTracked<Order>(o => o.Id == orderId);

        return await _dbContext.Orders
            .FromSqlInterpolated($"SELECT *, xmin FROM orders WHERE id = {orderId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Order>> LockOrdersByIdsAsync(
        IEnumerable<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();

        var sortedIds = orderIds.Distinct().OrderBy(id => id).ToArray();
        if (sortedIds.Length == 0)
        {
            return [];
        }

        var idSet = sortedIds.ToHashSet();
        DetachIfTracked<Order>(o => idSet.Contains(o.Id));

        return await _dbContext.Orders
            .FromSqlInterpolated($"SELECT *, xmin FROM orders WHERE id = ANY({sortedIds}) ORDER BY id ASC FOR UPDATE")
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Order>> LockAllActiveAccountOrdersAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        EnsureActiveTransaction();
        DetachIfTracked<Order>(o => o.AccountId == accountId);

        return await _dbContext.Orders
            .FromSqlInterpolated(
                $"SELECT *, xmin FROM orders WHERE account_id = {accountId} AND status IN (1, 2, 3) ORDER BY id ASC FOR UPDATE")
            .ToListAsync(cancellationToken);
    }

    private void EnsureActiveTransaction()
    {
        if (_dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Pessimistic row locks (SELECT ... FOR UPDATE) require an active database transaction.");
        }
    }

    private void DetachIfTracked<TEntity>(Func<TEntity, bool> predicate)
        where TEntity : class
    {
        var entries = _dbContext.ChangeTracker.Entries<TEntity>()
            .Where(e => predicate(e.Entity))
            .ToList();

        foreach (var entry in entries)
        {
            entry.State = EntityState.Detached;
        }
    }
}
