using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Modules.Portfolio;

namespace PerpArena.Api.Hubs;

[Authorize]
public sealed class TradingHub : Hub
{
    private readonly IPortfolioService _portfolioService;
    private readonly ISocialPresenceTracker _presenceTracker;

    public TradingHub(
        IPortfolioService portfolioService,
        ISocialPresenceTracker presenceTracker)
    {
        _portfolioService = portfolioService;
        _presenceTracker = presenceTracker;
    }

    public override async Task OnConnectedAsync()
    {
        var rawAccountId = Context.User?.FindFirst("account_id")?.Value;
        var rawUserId = Context.User?.FindFirst("sub")?.Value
            ?? Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(rawAccountId, out var accountId) || accountId == Guid.Empty)
        {
            Context.Abort();
            return;
        }

        if (Guid.TryParse(rawUserId, out var userId) && userId != Guid.Empty)
        {
            _presenceTracker.TrackConnected(accountId, userId, Context.ConnectionId);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, EventGroups.Account(accountId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _presenceTracker.TrackDisconnected(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task<PortfolioSummaryResponse> GetPortfolioSnapshot()
    {
        var result = await _portfolioService.GetPortfolioSummaryAsync(Context.ConnectionAborted);
        if (result.IsFailure)
        {
            throw new HubException(result.Error.Message);
        }

        return result.Value;
    }
}
