using Microsoft.EntityFrameworkCore;
using TradeCore.Application.Abstractions;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Portfolio;

namespace TradeCore.Infrastructure.Persistence.Repositories;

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

    private readonly TradeCoreDbContext _dbContext;

    public AnalyticsRepository(TradeCoreDbContext dbContext)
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
            .OrderBy(t => t.SequenceNumber)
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
            .OrderBy(e => e.SequenceNumber)
            .ToListAsync(cancellationToken);
    }
}
