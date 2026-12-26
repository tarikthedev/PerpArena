using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.Matching;
using PerpArena.Application.Modules.Orders;
using PerpArena.Application.Modules.Portfolio;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Infrastructure.Persistence;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Matching;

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
            var db = scope1.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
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
            var db = scope2.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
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
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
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

    [Fact]
    public async Task PartialFillAcrossTicks_ThenCancelRemainder_ShouldLeaveZeroReserveDustAndReconcileAll5Invariants()
    {
        var user = await RegisterUserAsync();
        var instrumentId = await GetInstrumentIdAsync("SUIUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Tick 1: Limit Buy 100 SUI @ 2.00 (5x => margin 40 + fee 0.08 = 40.08), Ask liquidity = 40
        marketData.UpdateQuote(new MarketQuote("SUIUSDT", 1.99m, 2.00m, 100m, 40m, DateTimeOffset.UtcNow));
        var order = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest("SUIUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 2.00m, Leverage: 5));
        order.InitialReservedAmount.ShouldBe(40.08m);
        await WaitForOrderStatusAsync(order.Id, OrderStatus.PartiallyFilled);

        await using (var scope1 = _factory.CreateAsyncScope())
        {
            var db = scope1.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var mid = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
            mid.FilledQuantity.ShouldBe(40m);
            mid.RemainingQuantity.ShouldBe(60m);
            mid.RemainingReservedAmount.ShouldBe(24.048m);
        }

        // Tick 2: Price improvement Ask = 1.90, liquidity = 25 => fills 25 more (total 65 filled, 35 remaining)
        marketData.UpdateQuote(new MarketQuote("SUIUSDT", 1.89m, 1.90m, 100m, 25m, DateTimeOffset.UtcNow));
        await RunMatchAsync(instrumentId);

        await using (var scope2 = _factory.CreateAsyncScope())
        {
            var db = scope2.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var afterSecond = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
            afterSecond.Status.ShouldBe(OrderStatus.PartiallyFilled);
            afterSecond.FilledQuantity.ShouldBe(65m);
            afterSecond.RemainingQuantity.ShouldBe(35m);
            afterSecond.RemainingReservedAmount.ShouldBe(14.028m);
        }

        // Cancel remaining 35 SUI
        var cancelRes = await CancelOrderAsync(user.AccessToken, order.Id);
        cancelRes.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using (var scope3 = _factory.CreateAsyncScope())
        {
            var db = scope3.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var finalOrder = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
            finalOrder.Status.ShouldBe(OrderStatus.Cancelled);
            finalOrder.RemainingReservedAmount.ShouldBe(0m);

            var pos = await db.Positions.AsNoTracking()
                .SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);
            pos.NetQuantity.ShouldBe(65m);
            pos.InitialMargin.ShouldBe(25.5m); // 16.0 (40*2/5) + 9.5 (25*1.9/5)
        }

        // Total fees: 0.032 (fill 1) + 0.019 (fill 2) = 0.051; Available = 100,000 - 25.5 - 0.051 = 99,974.449
        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 99_974.449m, expectedReserved: 0m, expectedPosMargin: 25.5m);
    }

    [Fact]
    public async Task StopLossOrder_WhenPriceGapsPastStop_ShouldTriggerAndExecuteAtGapPrice()
    {
        var user = await RegisterUserAsync();
        var instrumentId = await GetInstrumentIdAsync("HYPEUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open Long 10 HYPE @ 50.000 (5x => margin 100, fee 0.20)
        marketData.UpdateQuote(new MarketQuote("HYPEUSDT", 49.990m, 50.000m, 500m, 500m, DateTimeOffset.UtcNow));
        var openLong = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest("HYPEUSDT", OrderSide.Buy, OrderType.Limit, 10m, LimitPrice: 50.000m, Leverage: 5));
        await WaitForOrderStatusAsync(openLong.Id, OrderStatus.Filled);

        // Place Reduce-Only Stop-Loss Sell @ 48.000
        var stopLoss = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest("HYPEUSDT", OrderSide.Sell, OrderType.StopLoss, 10m, StopPrice: 48.000m, ReduceOnly: true));
        stopLoss.Status.ShouldBe("PendingTrigger");
        stopLoss.InitialReservedAmount.ShouldBe(0m);

        // Price gaps straight past 48.000 down to Bid = 45.500
        marketData.UpdateQuote(new MarketQuote("HYPEUSDT", 45.500m, 45.550m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 45.520m));
        await RunMatchAsync(instrumentId);
        await WaitForOrderStatusAsync(stopLoss.Id, OrderStatus.Filled);

        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        var filledStop = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == stopLoss.Id);
        filledStop.TriggeredAt.ShouldNotBeNull();
        filledStop.AverageFillPrice.ShouldBe(45.500m);

        var pos = await db.Positions.AsNoTracking()
            .SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);
        pos.NetQuantity.ShouldBe(0m);
        pos.InitialMargin.ShouldBe(0m);
        // -0.20 open fee + (45.50 - 50.00)*10 raw loss - 0.182 close fee = -45.382
        pos.CumulativeRealizedPnl.ShouldBe(-45.382m);

        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 99_954.618m, expectedReserved: 0m, expectedPosMargin: 0m);
    }

    [Fact]
    public async Task MarketOrder_SlippageCapExceededShouldRejectAndReleaseReserve_AndStaleQuoteShouldReturn503()
    {
        var user = await RegisterUserAsync();
        var uniId = await GetInstrumentIdAsync("UNIUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Part 1: Stale quote guard (30s old quote > 5s max staleness) => 503 Service Unavailable
        marketData.UpdateQuote(new MarketQuote("APTUSDT", 9.99m, 10.00m, 100m, 100m, DateTimeOffset.UtcNow.AddSeconds(-30)));
        using (var staleReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest("APTUSDT", OrderSide.Buy, OrderType.Market, 10m, Leverage: 5))
        })
        {
            staleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
            staleReq.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"stale-{Guid.NewGuid():N}");
            var staleRes = await _client.SendAsync(staleReq);
            staleRes.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }

        // Part 2: Market slippage cap breach => Rejected + full reserve release
        // Ask liquidity (0.05) < lotSize (0.1), so order rests Open until price jumps past +2% slippage cap (10.20)
        marketData.UpdateQuote(new MarketQuote("UNIUSDT", 9.99m, 10.00m, 100m, 0.05m, DateTimeOffset.UtcNow));
        var marketOrder = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest("UNIUSDT", OrderSide.Buy, OrderType.Market, 100m, Leverage: 5));
        marketOrder.Status.ShouldBe("Open");
        marketOrder.EffectiveCapPrice.ShouldBe(10.20m);

        // Spike Ask to 11.00 (> 10.20 cap) with full liquidity => must reject cleanly
        marketData.UpdateQuote(new MarketQuote("UNIUSDT", 10.95m, 11.00m, 500m, 500m, DateTimeOffset.UtcNow));
        await RunMatchAsync(uniId);
        await WaitForOrderStatusAsync(marketOrder.Id, OrderStatus.Rejected);

        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        var rejected = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == marketOrder.Id);
        rejected.RemainingReservedAmount.ShouldBe(0m);
        rejected.RejectionReason.ShouldNotBeNullOrWhiteSpace();

        await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 100_000m, expectedReserved: 0m, expectedPosMargin: 0m);
    }

    [Fact]
    public async Task CancelVsFillRace_ConcurrentCancelAndMatching_ShouldEndCleanlyWithZeroReservedBalance()
    {
        var instrumentId = await GetInstrumentIdAsync("INJUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        for (var i = 0; i < 5; i++)
        {
            var user = await RegisterUserAsync();

            // Place resting Limit Buy 10 INJ @ 18.00 while market is non-marketable at 20.00
            marketData.UpdateQuote(new MarketQuote("INJUSDT", 19.95m, 20.00m, 200m, 200m, DateTimeOffset.UtcNow));
            var resting = await PlaceOrderAsync(
                user.AccessToken,
                new PlaceOrderRequest("INJUSDT", OrderSide.Buy, OrderType.Limit, 10m, LimitPrice: 18.00m, Leverage: 5));
            resting.Status.ShouldBe("Open");

            // Drop Ask to 18.00 and race Cancel vs Match simultaneously
            marketData.UpdateQuote(new MarketQuote("INJUSDT", 17.95m, 18.00m, 200m, 200m, DateTimeOffset.UtcNow));
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var cancelTask = Task.Run(async () =>
            {
                await gate.Task;
                return await CancelOrderAsync(user.AccessToken, resting.Id);
            });

            var matchTask = Task.Run(async () =>
            {
                await gate.Task;
                return await RunMatchAsync(instrumentId);
            });

            gate.SetResult();
            var cancelRes = await cancelTask;
            await matchTask;

            cancelRes.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

            await using var scope = _factory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var finalOrder = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == resting.Id);
            finalOrder.Status.ShouldBeOneOf(OrderStatus.Filled, OrderStatus.Cancelled);
            finalOrder.RemainingReservedAmount.ShouldBe(0m);

            var pos = await db.Positions.AsNoTracking()
                .SingleOrDefaultAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instrumentId);

            if (finalOrder.Status == OrderStatus.Filled)
            {
                pos.ShouldNotBeNull();
                pos.NetQuantity.ShouldBe(10m);
                await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 99_963.928m, expectedReserved: 0m, expectedPosMargin: 36m);
            }
            else
            {
                (pos?.NetQuantity ?? 0m).ShouldBe(0m);
                await VerifyFullReconciliationAsync(user.AccessToken, expectedAvailable: 100_000m, expectedReserved: 0m, expectedPosMargin: 0m);
            }
        }
    }

    private async Task<HttpResponseMessage> CancelOrderAsync(string accessToken, Guid orderId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/orders/{orderId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"cancel-{Guid.NewGuid():N}");
        return await _client.SendAsync(req);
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
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var status = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
            if (status == expected) return;
            await Task.Delay(50);
        }

        throw new TimeoutException($"Order '{orderId}' did not reach status '{expected}' within 5 seconds.");
    }

    private async Task<Guid> GetInstrumentIdAsync(string symbol)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        return await db.Instruments.Where(i => i.Symbol == symbol).Select(i => i.Id).SingleAsync();
    }

    private async Task<OrderResponse> PlaceOrderAsync(string accessToken, PlaceOrderRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"m5-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"match-{Guid.NewGuid():N}@perparena.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    [Fact]
    public void TryConsumeLiquidity_ShouldEnforceCapOnSameSequence_AndNotRollbackSupersededTick()
    {
        var provider = new PerpArena.Infrastructure.MarketData.InMemoryMarketDataProvider();
        provider.UpdateQuote(new MarketQuote("BTCUSDT", 50_000m, 50_001m, 1.0m, 1.0m, DateTimeOffset.UtcNow));

        var snap1 = provider.GetQuoteSnapshot("BTCUSDT")!;
        provider.TryConsumeLiquidity("BTCUSDT", snap1.Sequence, OrderSide.Buy, 0.7m).ShouldBeTrue();
        provider.TryConsumeLiquidity("BTCUSDT", snap1.Sequence, OrderSide.Buy, 0.5m).ShouldBeFalse();
        provider.TryConsumeLiquidity("BTCUSDT", snap1.Sequence, OrderSide.Buy, 0.3m).ShouldBeTrue();

        // Simulate a newer live Binance WebSocket tick arriving while a DB fill transaction was in flight.
        provider.UpdateQuote(new MarketQuote("BTCUSDT", 50_002m, 50_003m, 2.0m, 2.0m, DateTimeOffset.UtcNow));
        provider.TryConsumeLiquidity("BTCUSDT", snap1.Sequence, OrderSide.Buy, 0.5m).ShouldBeTrue();
    }

    [Fact]
    public void Argon2PasswordHasher_ShouldRejectDemoSentinel_AndVerifyNewAndLegacyHashes()
    {
        var hasher = new PerpArena.Infrastructure.Security.Argon2PasswordHasher();

        hasher.Verify("anything", "$disabled$demo-sandbox").ShouldBeFalse();

        var newHash = hasher.Hash("StrongPass123!");
        newHash.ShouldContain("m=19456,t=2,p=1");
        hasher.Verify("StrongPass123!", newHash).ShouldBeTrue();
        hasher.Verify("WrongPass!", newHash).ShouldBeFalse();

        // Verify a legacy hash encoded with the previous 64 MiB / 3 / 2 parameters still authenticates.
        using var legacyArgon = new Konscious.Security.Cryptography.Argon2id(System.Text.Encoding.UTF8.GetBytes("LegacyPass1!"))
        {
            Salt = new byte[16] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 },
            MemorySize = 65536,
            Iterations = 3,
            DegreeOfParallelism = 2
        };
        var legacySaltB64 = Convert.ToBase64String(new byte[16] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 });
        var legacyHashB64 = Convert.ToBase64String(legacyArgon.GetBytes(32));
        var legacyEncoded = $"$argon2id$v=19$m=65536,t=3,p=2${legacySaltB64}${legacyHashB64}";

        hasher.Verify("LegacyPass1!", legacyEncoded).ShouldBeTrue();
    }
}
