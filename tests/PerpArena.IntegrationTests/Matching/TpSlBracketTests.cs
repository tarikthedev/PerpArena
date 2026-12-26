using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Abstractions;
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

public sealed class TpSlBracketTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public TpSlBracketTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task LongMarketOrder_WithBracketTpAndSl_WhenTpHits_ExecutesTpCancelsSlAndReconciles()
    {
        var user = await RegisterUserAsync();
        var instId = await GetInstrumentIdAsync("DOTUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        marketData.UpdateQuote(new MarketQuote("DOTUSDT", 9.990m, 10.000m, 500m, 500m, DateTimeOffset.UtcNow));

        var entry = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest(
                "DOTUSDT",
                OrderSide.Buy,
                OrderType.Market,
                Quantity: 100m,
                Leverage: 5,
                TakeProfitPrice: 12.000m,
                StopLossPrice: 9.000m));

        entry.TakeProfitPrice.ShouldBe(12.000m);
        entry.StopLossPrice.ShouldBe(9.000m);

        await RunMatchAsync(instId);

        Order tpChild;
        Order slChild;
        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var filledEntry = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == entry.Id);
            filledEntry.Status.ShouldBe(OrderStatus.Filled);

            var children = await db.Orders.AsNoTracking()
                .Where(o => o.ParentOrderId == entry.Id)
                .ToListAsync();
            children.Count.ShouldBe(2);

            tpChild = children.Single(c => c.Type == OrderType.TakeProfit);
            slChild = children.Single(c => c.Type == OrderType.StopLoss);
            tpChild.OcoGroupId.ShouldNotBeNull();
            slChild.OcoGroupId.ShouldBe(tpChild.OcoGroupId);
            tpChild.ReduceOnly.ShouldBeTrue();
            slChild.ReduceOnly.ShouldBeTrue();
            tpChild.Status.ShouldBe(OrderStatus.PendingTrigger);
            slChild.Status.ShouldBe(OrderStatus.PendingTrigger);
            tpChild.Quantity.ShouldBe(100m);
            slChild.Quantity.ShouldBe(100m);
        }

        // Price spikes to TP (Bid=12.100 >= 12.000)
        marketData.UpdateQuote(new MarketQuote("DOTUSDT", 12.100m, 12.120m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 12.110m));
        await RunMatchAsync(instId);

        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var finalTp = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == tpChild.Id);
            var finalSl = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == slChild.Id);
            finalTp.Status.ShouldBe(OrderStatus.Filled);
            finalTp.AverageFillPrice.ShouldBe(12.100m);
            finalSl.Status.ShouldBe(OrderStatus.Cancelled);

            var pos = await db.Positions.AsNoTracking()
                .SingleAsync(p => p.AccountId == user.User.AccountId && p.InstrumentId == instId);
            pos.NetQuantity.ShouldBe(0m);
            pos.InitialMargin.ShouldBe(0m);
        }

        // Open fee = 100*10*0.0004 = 0.40, close fee = 100*12.1*0.0004 = 0.484, raw PnL = +210
        await VerifyReconciledAsync(user.AccessToken, expectedAvailable: 100_209.116m);
    }

    [Fact]
    public async Task ShortLimitOrder_WithBracketTpAndSl_WhenSlHits_ExecutesSlCancelsTpAndReconciles()
    {
        var user = await RegisterUserAsync();
        var instId = await GetInstrumentIdAsync("LTCUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        marketData.UpdateQuote(new MarketQuote("LTCUSDT", 100.00m, 100.10m, 500m, 500m, DateTimeOffset.UtcNow));

        var entry = await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest(
                "LTCUSDT",
                OrderSide.Sell,
                OrderType.Limit,
                Quantity: 10m,
                LimitPrice: 100.00m,
                Leverage: 5,
                TakeProfitPrice: 90.00m,
                StopLossPrice: 105.00m));

        await RunMatchAsync(instId);

        Order tpChild;
        Order slChild;
        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var children = await db.Orders.AsNoTracking()
                .Where(o => o.ParentOrderId == entry.Id)
                .ToListAsync();
            children.Count.ShouldBe(2);
            tpChild = children.Single(c => c.Type == OrderType.TakeProfit);
            slChild = children.Single(c => c.Type == OrderType.StopLoss);
        }

        // Price jumps above SL (Ask=106.00 >= 105.00)
        marketData.UpdateQuote(new MarketQuote("LTCUSDT", 105.90m, 106.00m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 105.95m));
        await RunMatchAsync(instId);

        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var finalSl = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == slChild.Id);
            var finalTp = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == tpChild.Id);
            finalSl.Status.ShouldBe(OrderStatus.Filled);
            finalSl.AverageFillPrice.ShouldBe(106.00m);
            finalTp.Status.ShouldBe(OrderStatus.Cancelled);
        }

        // Open fee = 1000*0.0004 = 0.40, close fee = 1060*0.0004 = 0.424, raw PnL = -60
        await VerifyReconciledAsync(user.AccessToken, expectedAvailable: 99_939.176m);
    }

    [Fact]
    public async Task OpenPosition_SetUpdateAndClearTpSl_WorksAndExecutesCleanly()
    {
        var user = await RegisterUserAsync();
        var instId = await GetInstrumentIdAsync("ATOMUSDT");
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        marketData.UpdateQuote(new MarketQuote("ATOMUSDT", 9.990m, 10.000m, 500m, 500m, DateTimeOffset.UtcNow));
        await PlaceOrderAsync(
            user.AccessToken,
            new PlaceOrderRequest("ATOMUSDT", OrderSide.Buy, OrderType.Market, Quantity: 20m, Leverage: 5));
        await RunMatchAsync(instId);

        // Set TP/SL on open position
        var setRes = await SetTpSlAsync(user.AccessToken, "ATOMUSDT", new SetPositionTpSlRequest(12.000m, 8.500m));
        setRes.TakeProfitOrder.ShouldNotBeNull();
        setRes.StopLossOrder.ShouldNotBeNull();
        setRes.CancelledOrdersCount.ShouldBe(0);

        // Portfolio returns active TP/SL prices
        var portfolio = await GetPortfolioAsync(user.AccessToken);
        var pos = portfolio.OpenPositions.Single(p => p.Symbol == "ATOMUSDT");
        pos.TakeProfitPrice.ShouldBe(12.000m);
        pos.StopLossPrice.ShouldBe(8.500m);

        // Update TP/SL -> cancels previous 2 orders
        var updateRes = await SetTpSlAsync(user.AccessToken, "ATOMUSDT", new SetPositionTpSlRequest(13.000m, 9.000m));
        updateRes.CancelledOrdersCount.ShouldBe(2);
        updateRes.TakeProfitOrder!.StopPrice.ShouldBe(13.000m);
        updateRes.StopLossOrder!.StopPrice.ShouldBe(9.000m);

        // Clear TP/SL
        var clearRes = await SetTpSlAsync(user.AccessToken, "ATOMUSDT", new SetPositionTpSlRequest(null, null));
        clearRes.CancelledOrdersCount.ShouldBe(2);
        clearRes.TakeProfitOrder.ShouldBeNull();
        clearRes.StopLossOrder.ShouldBeNull();

        var afterClear = await GetPortfolioAsync(user.AccessToken);
        var posAfter = afterClear.OpenPositions.Single(p => p.Symbol == "ATOMUSDT");
        posAfter.TakeProfitPrice.ShouldBeNull();
        posAfter.StopLossPrice.ShouldBeNull();

        await VerifyReconciledAsync(user.AccessToken);
    }

    [Fact]
    public async Task InvalidBracketTpSlDirection_Returns400ValidationError()
    {
        var user = await RegisterUserAsync();
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();
        marketData.UpdateQuote(new MarketQuote("INJUSDT", 24.990m, 25.000m, 500m, 500m, DateTimeOffset.UtcNow));

        using var badSlReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest(
                "INJUSDT", OrderSide.Buy, OrderType.Market, 5m, Leverage: 5, StopLossPrice: 25.500m))
        };
        badSlReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        badSlReq.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"bad-sl-{Guid.NewGuid():N}");
        (await _client.SendAsync(badSlReq)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var badTpReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest(
                "INJUSDT", OrderSide.Buy, OrderType.Market, 5m, Leverage: 5, TakeProfitPrice: 24.500m))
        };
        badTpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        badTpReq.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"bad-tp-{Guid.NewGuid():N}");
        (await _client.SendAsync(badTpReq)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest($"tpsl-{Guid.NewGuid():N}@example.com", "StrongPass123!"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private async Task<Guid> GetInstrumentIdAsync(string symbol)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        return (await db.Instruments.AsNoTracking().SingleAsync(i => i.Symbol == symbol)).Id;
    }

    private async Task<OrderResponse> PlaceOrderAsync(string token, PlaceOrderRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"k-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private async Task<SetPositionTpSlResponse> SetTpSlAsync(string token, string symbol, SetPositionTpSlRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/portfolio/positions/{symbol}/tp-sl")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<SetPositionTpSlResponse>())!;
    }

    private async Task<PortfolioSummaryResponse> GetPortfolioAsync(string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/portfolio");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<PortfolioSummaryResponse>())!;
    }

    private async Task RunMatchAsync(Guid instrumentId)
    {
        await using var scope = _factory.CreateAsyncScope();
        var engine = scope.ServiceProvider.GetRequiredService<IOrderMatchingEngine>();
        await engine.ProcessInstrumentAsync(instrumentId);
    }

    private async Task VerifyReconciledAsync(string token, decimal? expectedAvailable = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/portfolio/reconciliation");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var report = (await res.Content.ReadFromJsonAsync<PortfolioReconciliationReport>())!;
        report.IsFullyReconciled.ShouldBeTrue();
        report.LedgerMatchesAccount.ShouldBeTrue();
        report.OrderReservesMatchAccount.ShouldBeTrue();
        report.PositionMarginMatchesAccount.ShouldBeTrue();
        if (expectedAvailable.HasValue)
        {
            report.AccountAvailable.ShouldBe(expectedAvailable.Value);
        }
    }
}
