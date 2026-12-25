using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TradeCore.Api.Extensions;
using TradeCore.Api.Security;
using TradeCore.Application.Modules.Orders;

namespace TradeCore.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController : ControllerBase
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string IdempotencyReplayedHeader = "Idempotency-Replayed";

    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    [EnableRateLimiting(RateLimitPolicies.Trading)]
    [HttpPost]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> PlaceOrder(
        [FromBody] PlaceOrderRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await _orderService.PlaceOrderAsync(request, idempotencyKey, cancellationToken);
        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        if (result.Value.IsReplayed)
        {
            Response.Headers[IdempotencyReplayedHeader] = "true";
        }

        return StatusCode(result.Value.StatusCode, result.Value.Payload);
    }

    [EnableRateLimiting(RateLimitPolicies.Trading)]
    [HttpDelete("{orderId:guid}")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelOrder(
        Guid orderId,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await _orderService.CancelOrderAsync(orderId, idempotencyKey, cancellationToken);
        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        if (result.Value.IsReplayed)
        {
            Response.Headers[IdempotencyReplayedHeader] = "true";
        }

        return StatusCode(result.Value.StatusCode, result.Value.Payload);
    }

    [HttpGet]
    [ProducesResponseType(typeof(OrderPageResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyOrders(
        [FromQuery] bool activeOnly = false,
        [FromQuery] string? symbol = null,
        [FromQuery] long? beforeSequence = null,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var result = await _orderService.GetMyOrdersAsync(activeOnly, symbol, beforeSequence, pageSize, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("{orderId:guid}")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyOrderById(Guid orderId, CancellationToken cancellationToken)
    {
        var result = await _orderService.GetMyOrderByIdAsync(orderId, cancellationToken);
        return result.ToActionResult(this);
    }
}
