using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class MatchingRepository : IMatchingRepository
{
    private static readonly OrderStatus[] ActiveStatuses =
    [
        OrderStatus.PendingTrigger,
        OrderStatus.Open,
        OrderStatus.PartiallyFilled
    ];

    private static readonly OrderStatus[] OpenStatuses =
    [
        OrderStatus.Open,
        OrderStatus.PartiallyFilled
    ];

    private readonly PerpArenaDbContext _dbContext;
    private readonly IDemoActivityTracker _demoActivityTracker;
    private readonly IClock _clock;

    public MatchingRepository(
        PerpArenaDbContext dbContext,
        IDemoActivityTracker demoActivityTracker,
        IClock clock)
    {
        _dbContext = dbContext;
        _demoActivityTracker = demoActivityTracker;
        _clock = clock;
    }

    private IQueryable<Guid> GetExcludedDemoAccountIdsQuery()
    {
        var npcIds = _demoActivityTracker.NpcFriendAccountIds.ToArray();
        var activeDemoIds = _demoActivityTracker.GetActiveDemoAccountIds(_clock.UtcNow);
        var suffix = _demoActivityTracker.DemoSandboxEmailSuffix;

        return _dbContext.TradingAccounts
            .AsNoTracking()
            .Join(
                _dbContext.Users.AsNoTracking(),
                a => a.UserId,
                u => u.Id,
                (a, u) => new { a.Id, u.Email })
            .Where(x =>
                npcIds.Contains(x.Id) ||
                (x.Email.EndsWith(suffix) && !activeDemoIds.Contains(x.Id)))
            .Select(x => x.Id);
    }

    public async Task<IReadOnlyList<Guid>> GetActiveInstrumentIdsWithOrdersAsync(
        CancellationToken cancellationToken = default) =>
        await _dbContext.Orders
            .AsNoTracking()
            .Where(o => ActiveStatuses.Contains(o.Status))
            .Select(o => o.InstrumentId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetActiveInstrumentIdsWithOrdersOrPositionsAsync(
        CancellationToken cancellationToken = default)
    {
        var excludedAccounts = GetExcludedDemoAccountIdsQuery();

        var orderInstruments = await _dbContext.Orders
            .AsNoTracking()
            .Where(o => ActiveStatuses.Contains(o.Status) && !excludedAccounts.Contains(o.AccountId))
            .Select(o => o.InstrumentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var positionInstruments = await _dbContext.Positions
            .AsNoTracking()
            .Where(p => p.NetQuantity != 0m && !excludedAccounts.Contains(p.AccountId))
            .Select(p => p.InstrumentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return orderInstruments.Union(positionInstruments).ToList();
    }

    public async Task<bool> HasActiveWorkForInstrumentAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default)
    {
        var excludedAccounts = GetExcludedDemoAccountIdsQuery();

        var hasActiveOrder = await _dbContext.Orders
            .AsNoTracking()
            .AnyAsync(o =>
                o.InstrumentId == instrumentId &&
                ActiveStatuses.Contains(o.Status) &&
                !excludedAccounts.Contains(o.AccountId), cancellationToken);

        if (hasActiveOrder)
        {
            return true;
        }

        return await _dbContext.Positions
            .AsNoTracking()
            .AnyAsync(p =>
                p.InstrumentId == instrumentId &&
                p.NetQuantity != 0m &&
                !excludedAccounts.Contains(p.AccountId), cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetAccountIdsWithOpenPositionAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default)
    {
        var excludedAccounts = GetExcludedDemoAccountIdsQuery();

        return await _dbContext.Positions
            .AsNoTracking()
            .Where(p => p.InstrumentId == instrumentId && p.NetQuantity != 0m && !excludedAccounts.Contains(p.AccountId))
            .Select(p => p.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OrderMatchCandidate>> GetPendingStopCandidatesAsync(
        Guid instrumentId,
        decimal bidPrice,
        decimal askPrice,
        CancellationToken cancellationToken = default)
    {
        var excludedAccounts = GetExcludedDemoAccountIdsQuery();

        return await _dbContext.Orders
            .AsNoTracking()
            .Where(o =>
                o.InstrumentId == instrumentId &&
                o.Status == OrderStatus.PendingTrigger &&
                o.StopPrice != null &&
                !excludedAccounts.Contains(o.AccountId) &&
                ((o.Type == OrderType.StopLoss &&
                    ((o.Side == OrderSide.Sell && bidPrice <= o.StopPrice.Value) ||
                     (o.Side == OrderSide.Buy && askPrice >= o.StopPrice.Value))) ||
                 (o.Type == OrderType.TakeProfit &&
                    ((o.Side == OrderSide.Sell && bidPrice >= o.StopPrice.Value) ||
                     (o.Side == OrderSide.Buy && askPrice <= o.StopPrice.Value)))))
            .OrderBy(o => o.SequenceNumber)
            .Select(o => new OrderMatchCandidate(o.Id, o.AccountId, o.Side, o.Type, o.LimitPrice, o.SequenceNumber))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetActiveOrderIdsForAccountInstrumentAsync(
        Guid accountId,
        Guid instrumentId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.Orders
            .AsNoTracking()
            .Where(o =>
                o.AccountId == accountId &&
                o.InstrumentId == instrumentId &&
                ActiveStatuses.Contains(o.Status))
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrderMatchCandidate>> GetEligibleOpenCandidatesAsync(
        Guid instrumentId,
        decimal bidPrice,
        decimal askPrice,
        CancellationToken cancellationToken = default)
    {
        var excludedAccounts = GetExcludedDemoAccountIdsQuery();

        return await _dbContext.Orders
            .AsNoTracking()
            .Where(o =>
                o.InstrumentId == instrumentId &&
                OpenStatuses.Contains(o.Status) &&
                !excludedAccounts.Contains(o.AccountId) &&
                ((o.Side == OrderSide.Buy &&
                    (o.Type != OrderType.Limit || (o.LimitPrice != null && o.LimitPrice.Value >= askPrice))) ||
                 (o.Side == OrderSide.Sell &&
                    (o.Type != OrderType.Limit || (o.LimitPrice != null && o.LimitPrice.Value <= bidPrice)))))
            .OrderBy(o => o.SequenceNumber)
            .Select(o => new OrderMatchCandidate(o.Id, o.AccountId, o.Side, o.Type, o.LimitPrice, o.SequenceNumber))
            .ToListAsync(cancellationToken);
    }

    public void AddOrder(Order order) => _dbContext.Orders.Add(order);

    public void AddPosition(Position position) => _dbContext.Positions.Add(position);

    public void AddTrade(Trade trade) => _dbContext.Trades.Add(trade);
}
