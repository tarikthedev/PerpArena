using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Analytics;

public interface IAnalyticsService
{
    Task<Result<MyAnalyticsResponse>> GetMyAnalyticsAsync(CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PerformanceAnalyticsDto>>> GetFriendsAnalyticsAsync(CancellationToken cancellationToken = default);

    Task<Result<PerformanceAnalyticsDto>> GetFriendAnalyticsByIdAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default);
}
