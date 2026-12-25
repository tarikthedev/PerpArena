using TradeCore.Application.Modules.Orders;
using TradeCore.Domain.Common;

namespace TradeCore.Application.Modules.Portfolio;

public interface IPortfolioService
{
    Task<Result<PortfolioSummaryResponse>> GetPortfolioSummaryAsync(CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PositionResponse>>> GetPositionsAsync(
        bool includeClosed,
        CancellationToken cancellationToken = default);

    Task<Result<TradePageResponse>> GetTradeHistoryAsync(
        string? symbol,
        Guid? orderId,
        long? beforeSequence,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<Result<IdempotentCommandResult<ClosePositionResponse>>> ClosePositionAsync(
        string symbol,
        ClosePositionRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<Result<PortfolioReconciliationReport>> GetMyReconciliationAsync(CancellationToken cancellationToken = default);
}
