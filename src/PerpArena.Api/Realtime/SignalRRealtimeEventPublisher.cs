using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using PerpArena.Api.Hubs;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Modules.MarketData;
using PerpArena.Application.Modules.Social;
using PerpArena.Domain.MarketData;

namespace PerpArena.Api.Realtime;

public sealed class SignalRRealtimeEventPublisher : IRealtimeEventPublisher
{
    private readonly IHubContext<TradingHub> _tradingHub;
    private readonly IHubContext<MarketHub> _marketHub;

    public SignalRRealtimeEventPublisher(
        IHubContext<TradingHub> tradingHub,
        IHubContext<MarketHub> marketHub)
    {
        _tradingHub = tradingHub;
        _marketHub = marketHub;
    }

    public async Task PublishAccountEventAsync(
        string targetGroup,
        string eventType,
        long sequenceNumber,
        string jsonPayload,
        CancellationToken cancellationToken = default)
    {
        using var document = JsonDocument.Parse(jsonPayload);
        var clonedData = document.RootElement.Clone();
        var envelope = new RealtimeEventEnvelope(sequenceNumber, eventType, clonedData);

        await _tradingHub.Clients
            .Group(targetGroup)
            .SendAsync(eventType, envelope, cancellationToken);
    }

    public async Task PublishMarketQuoteAsync(MarketQuote quote, CancellationToken cancellationToken = default)
    {
        var dto = new MarketQuoteDto(
            quote.Symbol,
            quote.BidPrice,
            quote.AskPrice,
            quote.AvailableBidVolume,
            quote.AvailableAskVolume,
            quote.TimestampUtc,
            quote.EffectiveMarkPrice,
            quote.IndexPrice,
            quote.FundingRate,
            quote.NextFundingTimeUtc,
            quote.QuoteVolume24h,
            quote.PriceChangePercent24h);

        await _marketHub.Clients
            .Group(MarketHub.SymbolGroup(quote.Symbol))
            .SendAsync(MarketHub.MarketQuoteUpdatedMethod, dto, cancellationToken);
    }

    public async Task PublishLeaderboardAsync(
        string targetGroup,
        IReadOnlyList<LeaderboardEntryDto> entries,
        CancellationToken cancellationToken = default)
    {
        await _tradingHub.Clients
            .Group(targetGroup)
            .SendAsync(TradingEventTypes.LeaderboardUpdated, entries, cancellationToken);
    }
}
