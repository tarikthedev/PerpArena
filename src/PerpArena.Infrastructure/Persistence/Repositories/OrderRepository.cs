using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Orders;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class OrderRepository : IOrderRepository
{
    private static readonly OrderStatus[] ActiveStatuses =
    [
        OrderStatus.PendingTrigger,
        OrderStatus.Open,
        OrderStatus.PartiallyFilled
    ];

    private readonly PerpArenaDbContext _dbContext;

    public OrderRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public void AddOrder(Order order) => _dbContext.Orders.Add(order);

    public Task<OrderOwnershipMeta?> GetOwnershipMetaAsync(Guid orderId, CancellationToken cancellationToken = default) =>
        _dbContext.Orders
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new OrderOwnershipMeta(o.Id, o.AccountId, o.InstrumentId, o.Side))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<Order?> GetByIdReadOnlyAsync(
        Guid orderId,
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        _dbContext.Orders
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == orderId && o.AccountId == accountId, cancellationToken);

    public async Task<IReadOnlyList<Order>> GetAccountOrdersPageAsync(
        Guid accountId,
        bool activeOnly,
        Guid? instrumentId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Orders
            .AsNoTracking()
            .Where(o => o.AccountId == accountId);

        if (activeOnly)
        {
            query = query.Where(o => ActiveStatuses.Contains(o.Status));
        }

        if (instrumentId.HasValue)
        {
            query = query.Where(o => o.InstrumentId == instrumentId.Value);
        }

        if (beforeSequence.HasValue)
        {
            query = query.Where(o => o.SequenceNumber < beforeSequence.Value);
        }

        return await query
            .OrderByDescending(o => o.SequenceNumber)
            .Take(takeCount)
            .ToListAsync(cancellationToken);
    }
}
