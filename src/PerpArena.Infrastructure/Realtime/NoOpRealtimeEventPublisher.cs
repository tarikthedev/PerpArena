using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Social;
using PerpArena.Domain.MarketData;

namespace PerpArena.Infrastructure.Realtime;

public sealed class NoOpRealtimeEventPublisher : IRealtimeEventPublisher
{
    public Task PublishAccountEventAsync(
        string targetGroup,
        string eventType,
        long sequenceNumber,
        string jsonPayload,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task PublishMarketQuoteAsync(MarketQuote quote, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task PublishLeaderboardAsync(
        string targetGroup,
        IReadOnlyList<LeaderboardEntryDto> entries,
        CancellationToken cancellationToken = default) => Task.CompletedTask;
}
