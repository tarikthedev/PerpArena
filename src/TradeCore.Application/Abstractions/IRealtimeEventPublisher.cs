using TradeCore.Application.Modules.Social;
using TradeCore.Domain.MarketData;

namespace TradeCore.Application.Abstractions;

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
