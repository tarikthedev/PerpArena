using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class AnalyticsRepository : IAnalyticsRepository
{
    private static readonly LedgerEntryType[] WalletChangingEntryTypes =
    [
        LedgerEntryType.InitialDeposit,
        LedgerEntryType.RealizedPnlCredit,
        LedgerEntryType.RealizedPnlDebit,
        LedgerEntryType.FeeCharge,
        LedgerEntryType.LiquidationInsuranceAbsorption
    ];

    private readonly PerpArenaDbContext _dbContext;

    public AnalyticsRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<Trade>> GetTradesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default)
    {
        var ids = accountIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        return await _dbContext.Trades
            .AsNoTracking()
            .Where(t => ids.Contains(t.AccountId))
            .OrderBy(t => t.ExecutedAt)
            .ThenBy(t => t.SequenceNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LedgerEntry>> GetWalletChangingLedgerEntriesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default)
    {
        var ids = accountIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        return await _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(e => ids.Contains(e.AccountId) && WalletChangingEntryTypes.Contains(e.EntryType))
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.SequenceNumber)
            .ToListAsync(cancellationToken);
    }
}
