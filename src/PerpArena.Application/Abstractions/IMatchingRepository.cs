using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;

namespace PerpArena.Application.Abstractions;

public sealed record OrderMatchCandidate(
    Guid OrderId,
    Guid AccountId,
    OrderSide Side,
    OrderType Type,
    decimal? LimitPrice,
    long SequenceNumber);

public interface IMatchingRepository
{
    Task<IReadOnlyList<Guid>> GetActiveInstrumentIdsWithOrdersAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetActiveInstrumentIdsWithOrdersOrPositionsAsync(CancellationToken cancellationToken = default);

    Task<bool> HasActiveWorkForInstrumentAsync(Guid instrumentId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetAccountIdsWithOpenPositionAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OrderMatchCandidate>> GetPendingStopCandidatesAsync(
        Guid instrumentId,
        decimal bidPrice,
        decimal askPrice,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetActiveOrderIdsForAccountInstrumentAsync(
        Guid accountId,
        Guid instrumentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OrderMatchCandidate>> GetEligibleOpenCandidatesAsync(
        Guid instrumentId,
        decimal bidPrice,
        decimal askPrice,
        CancellationToken cancellationToken = default);

    void AddOrder(Order order);

    void AddPosition(Position position);

    void AddTrade(Trade trade);
}
