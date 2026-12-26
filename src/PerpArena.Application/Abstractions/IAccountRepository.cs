using PerpArena.Application.Modules.Accounts;
using PerpArena.Domain.Accounts;

namespace PerpArena.Application.Abstractions;

public interface IAccountRepository
{
    Task<TradingAccount?> GetByIdReadOnlyAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> GetLedgerEntriesPageAsync(
        Guid accountId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default);

    void AddLedgerEntry(LedgerEntry entry);

    Task<AccountReconciliationReport?> GetReconciliationReportAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}
