using PerpArena.Application.Modules.Orders;
using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Portfolio;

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

    Task<Result<SetPositionTpSlResponse>> SetPositionTpSlAsync(
        string symbol,
        SetPositionTpSlRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<PortfolioReconciliationReport>> GetMyReconciliationAsync(CancellationToken cancellationToken = default);
}
