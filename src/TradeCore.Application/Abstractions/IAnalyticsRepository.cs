using TradeCore.Domain.Accounts;
using TradeCore.Domain.Portfolio;

namespace TradeCore.Application.Abstractions;

public interface IAnalyticsRepository
{
    Task<IReadOnlyList<Trade>> GetTradesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> GetWalletChangingLedgerEntriesByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default);
}
