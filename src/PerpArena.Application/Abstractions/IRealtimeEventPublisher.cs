using PerpArena.Application.Modules.Social;
using PerpArena.Domain.MarketData;

namespace PerpArena.Application.Abstractions;

public interface IRealtimeEventPublisher
{
    Task PublishAccountEventAsync(
        string targetGroup,
        string eventType,
        long sequenceNumber,
        string jsonPayload,
        CancellationToken cancellationToken = default);

    Task PublishMarketQuoteAsync(MarketQuote quote, CancellationToken cancellationToken = default);

    Task PublishLeaderboardAsync(
        string targetGroup,
        IReadOnlyList<LeaderboardEntryDto> entries,
        CancellationToken cancellationToken = default);
}
