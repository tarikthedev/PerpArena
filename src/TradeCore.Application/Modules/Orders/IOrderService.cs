using TradeCore.Domain.Common;

namespace TradeCore.Application.Modules.Orders;

public interface IOrderService
{
    Task<Result<IdempotentCommandResult<OrderResponse>>> PlaceOrderAsync(
        PlaceOrderRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<Result<IdempotentCommandResult<OrderResponse>>> CancelOrderAsync(
        Guid orderId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<Result<OrderPageResponse>> GetMyOrdersAsync(
        bool activeOnly,
        string? symbol,
        long? beforeSequence,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<Result<OrderResponse>> GetMyOrderByIdAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);
}
