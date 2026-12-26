using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Social;

public interface ISocialService
{
    Task<Result<FriendRequestItemDto>> SendFriendRequestAsync(
        SendFriendRequestDto request,
        CancellationToken cancellationToken = default);

    Task<Result<FriendRequestsResponse>> GetPendingRequestsAsync(CancellationToken cancellationToken = default);

    Task<Result> AcceptRequestAsync(Guid friendshipId, CancellationToken cancellationToken = default);

    Task<Result> DeclineOrCancelRequestAsync(Guid friendshipId, CancellationToken cancellationToken = default);

    Task<Result> RemoveFriendAsync(Guid friendshipId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<LeaderboardEntryDto>>> GetMyLeaderboardAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeaderboardEntryDto>> ComputeLeaderboardForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
