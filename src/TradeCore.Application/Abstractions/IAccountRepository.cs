using TradeCore.Application.Modules.Accounts;
using TradeCore.Domain.Accounts;

namespace TradeCore.Application.Abstractions;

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
