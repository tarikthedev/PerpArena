using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TradeCore.Api.Extensions;
using TradeCore.Application.Modules.Analytics;
using TradeCore.Application.Modules.Social;

namespace TradeCore.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/social")]
public sealed class SocialController : ControllerBase
{
    private readonly ISocialService _socialService;
    private readonly IAnalyticsService _analyticsService;

    public SocialController(ISocialService socialService, IAnalyticsService analyticsService)
    {
        _socialService = socialService;
        _analyticsService = analyticsService;
    }

    [HttpPost("friends/requests")]
    [ProducesResponseType(typeof(FriendRequestItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SendFriendRequest(
        [FromBody] SendFriendRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _socialService.SendFriendRequestAsync(request, cancellationToken);
        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        return StatusCode(StatusCodes.Status201Created, result.Value);
    }

    [HttpGet("friends/requests")]
    [ProducesResponseType(typeof(FriendRequestsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPendingRequests(CancellationToken cancellationToken)
    {
        var result = await _socialService.GetPendingRequestsAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpPost("friends/requests/{friendshipId:guid}/accept")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AcceptRequest(Guid friendshipId, CancellationToken cancellationToken)
    {
        var result = await _socialService.AcceptRequestAsync(friendshipId, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpPost("friends/requests/{friendshipId:guid}/decline")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeclineRequest(Guid friendshipId, CancellationToken cancellationToken)
    {
        var result = await _socialService.DeclineOrCancelRequestAsync(friendshipId, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpDelete("friends/{friendshipId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveFriend(Guid friendshipId, CancellationToken cancellationToken)
    {
        var result = await _socialService.RemoveFriendAsync(friendshipId, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("leaderboard")]
    [ProducesResponseType(typeof(IReadOnlyList<LeaderboardEntryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLeaderboard(CancellationToken cancellationToken)
    {
        var result = await _socialService.GetMyLeaderboardAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("analytics")]
    [ProducesResponseType(typeof(IReadOnlyList<PerformanceAnalyticsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFriendsAnalytics(CancellationToken cancellationToken)
    {
        var result = await _analyticsService.GetFriendsAnalyticsAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("analytics/{userId:guid}")]
    [ProducesResponseType(typeof(PerformanceAnalyticsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetFriendAnalytics(Guid userId, CancellationToken cancellationToken)
    {
        var result = await _analyticsService.GetFriendAnalyticsByIdAsync(userId, cancellationToken);
        return result.ToActionResult(this);
    }
}
