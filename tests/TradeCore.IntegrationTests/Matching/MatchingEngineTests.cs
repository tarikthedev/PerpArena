using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Events;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.Matching;
using TradeCore.Application.Modules.Orders;
using TradeCore.Application.Modules.Portfolio;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Infrastructure.Persistence;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests.Matching;

public sealed class MatchingEngineTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public MatchingEngineTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ShortPosition_OpenAndCloseWithProfit_ShouldSettleMarginAndReconcileAll5Invariants()
    {
        var user = await RegisterUserAsync();
        var instrumentId = await GetInstrumentIdAsync("AVAXUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open Short 100 AVAX @ Bid=50 with 10x leverage => position margin = 500
        marketData.UpdateQuote(new MarketQuote("AVAXUSDT", 50m, 50.10m, 200m, 200m, DateTimeOffset.UtcNow));
        var openShort = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("AVAXUSDT", OrderSide.Sell, OrderType.Limit, 100m, LimitPrice: 50m, Leverage: 10));
        await WaitForOrderStatusAsync(openShort.Id, OrderStatus.Filled);

        await using (var scope1 = _factory.CreateAsyncScope())
        {
            var db = scope1.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
            var pos = await db.Positions.SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);
            pos.PositionSide.ShouldBe("Short");
            pos.NetQuantity.ShouldBe(-100m);
            pos.AverageEntryPrice.ShouldBe(50m);
            pos.InitialMargin.ShouldBe(500m);

            var acc = await db.TradingAccounts.SingleAsync(a => a.Id == user.User.AccountId);
            acc.PositionMargin.ShouldBe(500m);
            acc.AvailableBalance.ShouldBe(99_498m); // 100,000 - 500 margin - 2 fee (0.04% of 5,000)
            acc.ReservedBalance.ShouldBe(0m);
        }

        // Price drops to Ask=40 -> Close Short with ReduceOnly Buy 100 => Realized PnL = +1,000, fee = 1.6 (0.04% of 4,000)
        marketData.UpdateQuote(new MarketQuote("AVAXUSDT", 39.90m, 40m, 200m, 200m, DateTimeOffset.UtcNow));
        var closeShort = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("AVAXUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 40m, ReduceOnly: true));
        closeShort.InitialReservedAmount.ShouldBe(0m);
        await WaitForOrderStatusAsync(closeShort.Id, OrderStatus.Filled);

        await using (var scope2 = _factory.CreateAsyncScope())
        {
            var db = scope2.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
            var trades = await db.Trades.Where(t => t.AccountId == user.User.AccountId).ToListAsync();
            trades.Count.ShouldBe(2);
            trades.All(t => t.FeeAmount > 0m).ShouldBeTrue();
        }

        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 100_996.4m, expectedReserved: 0m, expectedPosMargin: 0m);
    }

    [Fact]
    public async Task PositionFlip_LongToShortInSingleAtomicOrder_ShouldReconcileAll5Invariants()
    {
        var user = await RegisterUserAsync();
        var instrumentId = await GetInstrumentIdAsync("LINKUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open Long 100 LINK @ Ask=20 (5x => margin=400)
        marketData.UpdateQuote(new MarketQuote("LINKUSDT", 19.95m, 20m, 500m, 500m, DateTimeOffset.UtcNow));
        var buy = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("LINKUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 20m, Leverage: 5));
        await WaitForOrderStatusAsync(buy.Id, OrderStatus.Filled);

        // Flip with Sell 250 LINK @ Bid=22 (5x):
        // Closes 100 Long (+200 PnL, releases 400 margin), opens 150 Short @ 22 (locks 660 margin)
        marketData.UpdateQuote(new MarketQuote("LINKUSDT", 22m, 22.05m, 500m, 500m, DateTimeOffset.UtcNow));
        var flip = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("LINKUSDT", OrderSide.Sell, OrderType.Limit, 250m, LimitPrice: 22m, Leverage: 5));
        await WaitForOrderStatusAsync(flip.Id, OrderStatus.Filled);

        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
        var pos = await db.Positions.SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);
        pos.PositionSide.ShouldBe("Short");
        pos.NetQuantity.ShouldBe(-150m);
        pos.AverageEntryPrice.ShouldBe(22m);
        pos.InitialMargin.ShouldBe(660m);
        pos.CumulativeRealizedPnl.ShouldBe(197m); // -0.8 open fee + 200 raw PnL - 2.2 flip fee

        // Wallet = 100,197; PositionMargin = 660; Available = 99,537
        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 99_537m, expectedReserved: 0m, expectedPosMargin: 660m);
    }

    [Fact]
    public async Task AutomaticLiquidation_WhenEquityFallsBelowMaintenanceMargin_ShouldCancelOrdersLiquidateAndEmitOutboxEvent()
    {
        var user = await RegisterUserAsync();
        var instrumentId = await GetInstrumentIdAsync("BTCUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open 20x Long 20 BTC @ 50,000 => Notional = 1,000,000, InitialMargin = 50,000, Remaining Available = 50,000
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 49_999m, 50_000m, 100m, 100m, DateTimeOffset.UtcNow));
        var openLong = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("BTCUSDT", OrderSide.Buy, OrderType.Limit, 20m, LimitPrice: 50_000m, Leverage: 20));
        await WaitForOrderStatusAsync(openLong.Id, OrderStatus.Filled);

        // Place a resting Limit Buy order that must be auto-cancelled upon liquidation.
        var restingOrder = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("BTCUSDT", OrderSide.Buy, OrderType.Limit, 1m, LimitPrice: 30_000m, Leverage: 10));

        // Crash mark price to 44,500 => UnrealizedPnL = (44,500 - 50,000)*20 = -110,000 (gap beyond 100,000 wallet!)
        // Equity = -10,000 <= TotalMM => MUST LIQUIDATE and absorb negative deficit via Insurance Fund!
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 44_499m, 44_500m, 100m, 100m, DateTimeOffset.UtcNow, MarkPrice: 44_500m));
        await RunMatchAsync(instrumentId);

        await WaitForOrderStatusAsync(restingOrder.Id, OrderStatus.Cancelled);

        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
        var pos = await db.Positions.SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);
        pos.NetQuantity.ShouldBe(0m);
        pos.InitialMargin.ShouldBe(0m);

        var account = await db.TradingAccounts.SingleAsync(a => a.Id == user.User.AccountId);
        account.AvailableBalance.ShouldBe(0m);
        account.ReservedBalance.ShouldBe(0m);
        account.PositionMargin.ShouldBe(0m);

        var liqTrade = await db.Trades.SingleAsync(t => t.AccountId == user.User.AccountId && t.IsLiquidation);
        liqTrade.Quantity.ShouldBe(20m);

        var hasLiqEvent = await db.OutboxMessages.AnyAsync(m =>
            m.TargetGroup == EventGroups.Account(user.User.AccountId) &&
            m.EventType == TradingEventTypes.AccountLiquidated);
        hasLiqEvent.ShouldBeTrue();

        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 0m, expectedReserved: 0m, expectedPosMargin: 0m);
    }

    private async Task VerifyFullReconciliationAsync(string accessToken, decimal expectedAvailable, decimal expectedReserved, decimal expectedPosMargin)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/portfolio/reconciliation");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rec = (await res.Content.ReadFromJsonAsync<PortfolioReconciliationReport>())!;
        rec.LedgerMatchesAccount.ShouldBeTrue();
        rec.OrderReservesMatchAccount.ShouldBeTrue();
        rec.PositionMarginMatchesAccount.ShouldBeTrue();
        rec.IsFullyReconciled.ShouldBeTrue();
        rec.AccountAvailable.ShouldBe(expectedAvailable);
        rec.AccountReserved.ShouldBe(expectedReserved);
        rec.AccountPositionMargin.ShouldBe(expectedPosMargin);
    }

    private async Task<MatchCycleResult> RunMatchAsync(Guid instrumentId)
    {
        await using var scope = _factory.CreateAsyncScope();
        var engine = scope.ServiceProvider.GetRequiredService<IOrderMatchingEngine>();
        return await engine.ProcessInstrumentAsync(instrumentId);
    }

    private async Task WaitForOrderStatusAsync(Guid orderId, OrderStatus expected)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var scope = _factory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
            var status = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
            if (status == expected) return;
            await Task.Delay(50);
        }

        throw new TimeoutException($"Order '{orderId}' did not reach status '{expected}' within 5 seconds.");
    }

    private async Task<Guid> GetInstrumentIdAsync(string symbol)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
        return await db.Instruments.Where(i => i.Symbol == symbol).Select(i => i.Id).SingleAsync();
    }

    private async Task<OrderResponse> PlaceOrderAsync(string accessToken, PlaceOrderRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"m5-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"match-{Guid.NewGuid():N}@tradecore.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
