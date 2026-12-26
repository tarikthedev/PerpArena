using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PerpArena.Api.Extensions;
using PerpArena.Api.Security;
using PerpArena.Application.Modules.Analytics;
using PerpArena.Application.Modules.Portfolio;

namespace PerpArena.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/portfolio")]
public sealed class PortfolioController : ControllerBase
{
    private readonly IPortfolioService _portfolioService;
    private readonly IAnalyticsService _analyticsService;

    public PortfolioController(IPortfolioService portfolioService, IAnalyticsService analyticsService)
    {
        _portfolioService = portfolioService;
        _analyticsService = analyticsService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PortfolioSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSummary(CancellationToken cancellationToken)
    {
        var result = await _portfolioService.GetPortfolioSummaryAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("positions")]
    [ProducesResponseType(typeof(IReadOnlyList<PositionResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetPositions(
        [FromQuery] bool includeClosed = false,
        CancellationToken cancellationToken = default)
    {
        var result = await _portfolioService.GetPositionsAsync(includeClosed, cancellationToken);
        return result.ToActionResult(this);
    }

    [EnableRateLimiting(RateLimitPolicies.Trading)]
    [HttpPost("positions/{symbol}/close")]
    [ProducesResponseType(typeof(ClosePositionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ClosePosition(
        string symbol,
        [FromBody] ClosePositionRequest? request,
        [FromHeader(Name = OrdersController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await _portfolioService.ClosePositionAsync(
            symbol,
            request ?? new ClosePositionRequest(false),
            idempotencyKey,
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        if (result.Value.IsReplayed)
        {
            Response.Headers[OrdersController.IdempotencyReplayedHeader] = "true";
        }

        return StatusCode(result.Value.StatusCode, result.Value.Payload);
    }

    [EnableRateLimiting(RateLimitPolicies.Trading)]
    [HttpPost("positions/{symbol}/tp-sl")]
    [ProducesResponseType(typeof(SetPositionTpSlResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetPositionTpSl(
        string symbol,
        [FromBody] SetPositionTpSlRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _portfolioService.SetPositionTpSlAsync(symbol, request, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("trades")]
    [ProducesResponseType(typeof(TradePageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetTrades(
        [FromQuery] string? symbol = null,
        [FromQuery] Guid? orderId = null,
        [FromQuery] long? beforeSequence = null,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var result = await _portfolioService.GetTradeHistoryAsync(symbol, orderId, beforeSequence, pageSize, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("reconciliation")]
    [ProducesResponseType(typeof(PortfolioReconciliationReport), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetReconciliation(CancellationToken cancellationToken)
    {
        var result = await _portfolioService.GetMyReconciliationAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("analytics")]
    [ProducesResponseType(typeof(MyAnalyticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetAnalytics(CancellationToken cancellationToken)
    {
        var result = await _analyticsService.GetMyAnalyticsAsync(cancellationToken);
        return result.ToActionResult(this);
    }
}
