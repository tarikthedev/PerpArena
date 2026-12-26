namespace PerpArena.Application.Modules.Social;

public sealed record SendFriendRequestDto(string Email);

public sealed record FriendRequestItemDto(
    Guid FriendshipId,
    Guid UserId,
    string Handle,
    string Direction,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record FriendRequestsResponse(
    IReadOnlyList<FriendRequestItemDto> Incoming,
    IReadOnlyList<FriendRequestItemDto> Outgoing);

/// <summary>
/// Strictly privacy-safe leaderboard row: contains aggregate equity &amp; PnL only.
/// Never exposes open positions, symbols, sizes, entry prices, orders, or trades.
/// </summary>
public sealed record LeaderboardEntryDto(
    Guid FriendshipId,
    Guid UserId,
    string Handle,
    bool IsCurrentUser,
    int Rank,
    decimal TotalEquity,
    decimal TotalPnl,
    decimal ReturnPercent,
    decimal UnrealizedPnl,
    decimal RealizedPnl,
    bool IsInMarket,
    DateTimeOffset UpdatedAt);
