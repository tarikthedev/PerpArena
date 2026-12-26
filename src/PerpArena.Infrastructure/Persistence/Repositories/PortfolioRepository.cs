using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Portfolio;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class PortfolioRepository : IPortfolioRepository
{
    private static readonly OrderStatus[] ActiveStatuses =
    [
        OrderStatus.PendingTrigger,
        OrderStatus.Open,
        OrderStatus.PartiallyFilled
    ];

    private readonly PerpArenaDbContext _dbContext;

    public PortfolioRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<Position>> GetAccountPositionsAsync(
        Guid accountId,
        bool includeClosed,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Positions
            .AsNoTracking()
            .Where(p => p.AccountId == accountId);

        if (!includeClosed)
        {
            query = query.Where(p => p.NetQuantity != 0m);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Trade>> GetAccountTradesPageAsync(
        Guid accountId,
        Guid? instrumentId,
        Guid? orderId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Trades
            .AsNoTracking()
            .Where(t => t.AccountId == accountId);

        if (instrumentId.HasValue)
        {
            query = query.Where(t => t.InstrumentId == instrumentId.Value);
        }

        if (orderId.HasValue)
        {
            query = query.Where(t => t.OrderId == orderId.Value);
        }

        if (beforeSequence.HasValue)
        {
            query = query.Where(t => t.SequenceNumber < beforeSequence.Value);
        }

        return await query
            .OrderByDescending(t => t.SequenceNumber)
            .Take(takeCount)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetActiveOrderIdsForInstrumentAsync(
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

    public async Task<IReadOnlyList<Order>> GetActiveTpSlOrdersForAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.Orders
            .AsNoTracking()
            .Where(o =>
                o.AccountId == accountId &&
                o.ReduceOnly &&
                (o.Type == OrderType.TakeProfit || o.Type == OrderType.StopLoss) &&
                ActiveStatuses.Contains(o.Status))
            .OrderByDescending(o => o.SequenceNumber)
            .ToListAsync(cancellationToken);

    public async Task<PortfolioReconciliationReport?> GetFullReconciliationReportAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        var account = await _dbContext.TradingAccounts
            .AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new { a.Id, a.AvailableBalance, a.ReservedBalance, a.PositionMargin })
            .SingleOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            return null;
        }

        // Invariants 1, 2, 3: All three account buckets match immutable LedgerEntry delta sums.
        var ledgerSums = await _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(e => e.AccountId == accountId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                AvailableSum = g.Sum(e => e.AvailableDelta),
                ReservedSum = g.Sum(e => e.ReservedDelta),
                PositionMarginSum = g.Sum(e => e.PositionMarginDelta)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var ledgerAvailableSum = ledgerSums?.AvailableSum ?? 0m;
        var ledgerReservedSum = ledgerSums?.ReservedSum ?? 0m;
        var ledgerPositionMarginSum = ledgerSums?.PositionMarginSum ?? 0m;

        var ledgerMatchesAccount =
            account.AvailableBalance == ledgerAvailableSum &&
            account.ReservedBalance == ledgerReservedSum &&
            account.PositionMargin == ledgerPositionMarginSum;

        // Invariant 4: Account.ReservedBalance == SUM(active_orders.remaining_reserved_amount) across both Buy and Sell.
        var activeOrdersReservedSum = await _dbContext.Orders
            .AsNoTracking()
            .Where(o => o.AccountId == accountId && ActiveStatuses.Contains(o.Status))
            .SumAsync(o => (decimal?)o.RemainingReservedAmount, cancellationToken) ?? 0m;

        var orderReservesMatchAccount = account.ReservedBalance == activeOrdersReservedSum;

        // Invariant 5: Account.PositionMargin == SUM(positions.initial_margin) and flat positions hold 0 margin.
        var positionRows = await _dbContext.Positions
            .AsNoTracking()
            .Where(p => p.AccountId == accountId)
            .Select(p => new { p.NetQuantity, p.InitialMargin })
            .ToListAsync(cancellationToken);

        var openPositionsInitialMarginSum = positionRows.Sum(p => p.InitialMargin);
        var flatPositionsHaveZeroMargin = positionRows.All(p => p.NetQuantity != 0m || p.InitialMargin == 0m);
        var positionMarginMatchesAccount =
            flatPositionsHaveZeroMargin &&
            account.PositionMargin == openPositionsInitialMarginSum;

        var nonNegativeBuckets =
            account.AvailableBalance >= 0m &&
            account.ReservedBalance >= 0m &&
            account.PositionMargin >= 0m;

        var isFullyReconciled =
            nonNegativeBuckets &&
            ledgerMatchesAccount &&
            orderReservesMatchAccount &&
            positionMarginMatchesAccount;

        return new PortfolioReconciliationReport(
            account.Id,
            account.AvailableBalance,
            ledgerAvailableSum,
            account.ReservedBalance,
            ledgerReservedSum,
            account.PositionMargin,
            ledgerPositionMarginSum,
            activeOrdersReservedSum,
            openPositionsInitialMarginSum,
            ledgerMatchesAccount,
            orderReservesMatchAccount,
            positionMarginMatchesAccount,
            isFullyReconciled);
    }
}
