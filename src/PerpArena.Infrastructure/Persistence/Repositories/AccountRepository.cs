using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Accounts;
using PerpArena.Domain.Accounts;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class AccountRepository : IAccountRepository
{
    private readonly PerpArenaDbContext _dbContext;

    public AccountRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<TradingAccount?> GetByIdReadOnlyAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        _dbContext.TradingAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> GetLedgerEntriesPageAsync(
        Guid accountId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(e => e.AccountId == accountId);

        if (beforeSequence.HasValue)
        {
            query = query.Where(e => e.SequenceNumber < beforeSequence.Value);
        }

        return await query
            .OrderByDescending(e => e.SequenceNumber)
            .Take(takeCount)
            .ToListAsync(cancellationToken);
    }

    public void AddLedgerEntry(LedgerEntry entry) => _dbContext.LedgerEntries.Add(entry);

    public async Task<AccountReconciliationReport?> GetReconciliationReportAsync(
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

        var sums = await _dbContext.LedgerEntries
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

        var availableSum = sums?.AvailableSum ?? 0m;
        var reservedSum = sums?.ReservedSum ?? 0m;
        var positionMarginSum = sums?.PositionMarginSum ?? 0m;
        var isBalanced =
            account.AvailableBalance == availableSum &&
            account.ReservedBalance == reservedSum &&
            account.PositionMargin == positionMarginSum;

        return new AccountReconciliationReport(
            account.Id,
            account.AvailableBalance,
            availableSum,
            account.ReservedBalance,
            reservedSum,
            account.PositionMargin,
            positionMarginSum,
            isBalanced);
    }
}
