using PerpArena.Domain.Accounts;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Application.Abstractions;

public interface IAnalyticsRepository
{
    Task<IReadOnlyList<Trade>> GetTradesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> GetWalletChangingLedgerEntriesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default);
}
