using TradeCore.Domain.Accounts;
using TradeCore.Domain.Orders;
using TradeCore.Domain.Portfolio;

namespace TradeCore.Application.Abstractions;

/// <summary>
/// Pessimistic row-level locking abstraction for PostgreSQL transactions.
/// To prevent deadlocks, callers MUST always acquire locks in this strict global order:
/// 1. TradingAccount (ordered by AccountId ASC)
/// 2. Position (ordered by InstrumentId ASC)
/// 3. Order (ordered by OrderId ASC)
/// </summary>
public interface IRowLocker
{
    Task<TradingAccount?> LockAccountAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<Position?> LockPositionAsync(Guid accountId, Guid instrumentId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Position>> LockAllAccountPositionsAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<Order?> LockOrderAsync(Guid orderId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Order>> LockOrdersByIdsAsync(
        IEnumerable<Guid> orderIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Order>> LockAllActiveAccountOrdersAsync(Guid accountId, CancellationToken cancellationToken = default);
}
