using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.Social;
using TradeCore.Domain.MarketData;

namespace TradeCore.Infrastructure.Realtime;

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
