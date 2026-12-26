using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.MarketData;

namespace PerpArena.Api.Hubs;

[AllowAnonymous]
public sealed class MarketHub : Hub
{
    public const string MarketQuoteUpdatedMethod = "MarketQuoteUpdated";

    private readonly IMarketDataProvider _marketDataProvider;

    public MarketHub(IMarketDataProvider marketDataProvider)
    {
        _marketDataProvider = marketDataProvider;
    }

    public static string SymbolGroup(string normalizedSymbol) => $"symbol:{normalizedSymbol}";

    public async Task SubscribeSymbol(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            throw new HubException("Symbol is required.");
        }

        var normalized = symbol.Trim().ToUpperInvariant();
        await Groups.AddToGroupAsync(Context.ConnectionId, SymbolGroup(normalized), Context.ConnectionAborted);

        var latest = _marketDataProvider.GetLatestQuote(normalized);
        if (latest is not null)
        {
            var dto = new MarketQuoteDto(
                latest.Symbol,
                latest.BidPrice,
                latest.AskPrice,
                latest.AvailableBidVolume,
                latest.AvailableAskVolume,
                latest.TimestampUtc,
                latest.EffectiveMarkPrice,
                latest.IndexPrice,
                latest.FundingRate,
                latest.NextFundingTimeUtc,
                latest.QuoteVolume24h,
                latest.PriceChangePercent24h);

            await Clients.Caller.SendAsync(MarketQuoteUpdatedMethod, dto, Context.ConnectionAborted);
        }
    }

    public async Task UnsubscribeSymbol(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return;
        }

        var normalized = symbol.Trim().ToUpperInvariant();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, SymbolGroup(normalized), Context.ConnectionAborted);
    }
}
