using PerpArena.Application.Modules.Portfolio;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Application.Abstractions;

public interface IPortfolioRepository
{
    Task<IReadOnlyList<Position>> GetAccountPositionsAsync(
        Guid accountId,
        bool includeClosed,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Trade>> GetAccountTradesPageAsync(
        Guid accountId,
        Guid? instrumentId,
        Guid? orderId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetActiveOrderIdsForInstrumentAsync(
        Guid accountId,
        Guid instrumentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Order>> GetActiveTpSlOrdersForAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<PortfolioReconciliationReport?> GetFullReconciliationReportAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}
