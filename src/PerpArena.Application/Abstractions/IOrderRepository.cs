using PerpArena.Domain.Orders;

namespace PerpArena.Application.Abstractions;

public sealed record OrderOwnershipMeta(
    Guid OrderId,
    Guid AccountId,
    Guid InstrumentId,
    OrderSide Side);

public interface IOrderRepository
{
    void AddOrder(Order order);

    Task<OrderOwnershipMeta?> GetOwnershipMetaAsync(Guid orderId, CancellationToken cancellationToken = default);

    Task<Order?> GetByIdReadOnlyAsync(
        Guid orderId,
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Order>> GetAccountOrdersPageAsync(
        Guid accountId,
        bool activeOnly,
        Guid? instrumentId,
        long? beforeSequence,
        int takeCount,
        CancellationToken cancellationToken = default);
}
