using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.Orders;
using TradeCore.Application.Modules.Portfolio;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Infrastructure.Persistence;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests.Portfolio;

public sealed class PortfolioEndpointsTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public PortfolioEndpointsTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PortfolioSummary_WithLongAndShortPositions_ShouldComputeCrossMarginEquityAndLiqPrice()
    {
        var user = await RegisterUserAsync();
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open Long 100 DOT @ 10 (5x => margin = 200)
        marketData.UpdateQuote(new MarketQuote("DOTUSDT", 9.99m, 10m, 500m, 500m, DateTimeOffset.UtcNow));
        var longOrder = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("DOTUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 10m, Leverage: 5));
        await WaitForOrderStatusAsync(longOrder.Id, OrderStatus.Filled);

        // Open Short 10 LTC @ 100 (10x => margin = 100)
        marketData.UpdateQuote(new MarketQuote("LTCUSDT", 100m, 100.1m, 100m, 100m, DateTimeOffset.UtcNow));
        var shortOrder = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("LTCUSDT", OrderSide.Sell, OrderType.Limit, 10m, LimitPrice: 100m, Leverage: 10));
        await WaitForOrderStatusAsync(shortOrder.Id, OrderStatus.Filled);

        // Mark moves: DOT -> 12 (+200 uPnL), LTC -> 90 (+100 uPnL)
        marketData.UpdateQuote(new MarketQuote("DOTUSDT", 11.99m, 12.01m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 12m));
        marketData.UpdateQuote(new MarketQuote("LTCUSDT", 89.9m, 90.1m, 100m, 100m, DateTimeOffset.UtcNow, MarkPrice: 90m));

        var summary = await GetJsonAsync<PortfolioSummaryResponse>("/api/v1/portfolio", user.AccessToken);
        summary.OpenPositionCount.ShouldBe(2);
        summary.PositionMargin.ShouldBe(300m);
        summary.WalletBalance.ShouldBe(99_999.2m); // 100,000 - 0.4 (DOT fee) - 0.4 (LTC fee)
        summary.TotalUnrealizedPnl.ShouldBe(300m);
        summary.TotalEquity.ShouldBe(100_299.2m);
        summary.HasCompleteMarketValuation.ShouldBeTrue();

        var dot = summary.OpenPositions.Single(p => p.Symbol == "DOTUSDT");
        dot.Side.ShouldBe("Long");
        dot.RoePercent.ShouldBe(100m); // +200 / 200 * 100

        var ltc = summary.OpenPositions.Single(p => p.Symbol == "LTCUSDT");
        ltc.Side.ShouldBe("Short");
        ltc.RoePercent.ShouldBe(100m); // +100 / 100 * 100
        ltc.LiquidationPrice.ShouldNotBeNull();
    }

    [Fact]
    public async Task CloseShortPosition_WithCancelActiveOrders_ShouldFlattenAndReconcile()
    {
        var user = await RegisterUserAsync();
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        marketData.UpdateQuote(new MarketQuote("BNBUSDT", 500m, 500.5m, 100m, 100m, DateTimeOffset.UtcNow));
        var openShort = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("BNBUSDT", OrderSide.Sell, OrderType.Limit, 2m, LimitPrice: 500m, Leverage: 10));
        await WaitForOrderStatusAsync(openShort.Id, OrderStatus.Filled);

        // Add resting Stop-Loss Buy order
        var stop = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("BNBUSDT", OrderSide.Buy, OrderType.StopLoss, 2m, StopPrice: 550m, ReduceOnly: true));
        stop.Status.ShouldBe("PendingTrigger");

        // Close Short @ Ask=480 -> Realized PnL = (500 - 480) * 2 = +40
        marketData.UpdateQuote(new MarketQuote("BNBUSDT", 479.5m, 480m, 100m, 100m, DateTimeOffset.UtcNow));
        using var closeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/portfolio/positions/BNBUSDT/close")
        {
            Content = JsonContent.Create(new ClosePositionRequest(CancelActiveOrders: true))
        };
        closeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        closeReq.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"close-{Guid.NewGuid():N}");
        var closeRes = await _client.SendAsync(closeReq);
        closeRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var closeBody = (await closeRes.Content.ReadFromJsonAsync<ClosePositionResponse>())!;
        closeBody.CancelledOrdersCount.ShouldBe(1);
        await WaitForOrderStatusAsync(closeBody.CloseOrder.Id, OrderStatus.Filled);

        var rec = await GetJsonAsync<PortfolioReconciliationReport>("/api/v1/portfolio/reconciliation", user.AccessToken);
        rec.IsFullyReconciled.ShouldBeTrue();
        // 100,000 - 0.4 (open fee) + 40 (raw PnL) - 0.384 (close fee) = 100,039.216
        rec.AccountAvailable.ShouldBe(100_039.216m);
        rec.AccountReserved.ShouldBe(0m);
        rec.AccountPositionMargin.ShouldBe(0m);
    }

    [Fact]
    public async Task PartialClosePosition_ShouldReducePositionSettleRealizedPnlAndReconcileAll5Invariants()
    {
        var user = await RegisterUserAsync();
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Open Long 10 SOL @ 100 (5x => InitialMargin = 200)
        marketData.UpdateQuote(new MarketQuote("SOLUSDT", 99.90m, 100m, 100m, 100m, DateTimeOffset.UtcNow));
        var openLong = await PlaceOrderAsync(user.AccessToken, new PlaceOrderRequest("SOLUSDT", OrderSide.Buy, OrderType.Limit, 10m, LimitPrice: 100m, Leverage: 5));
        await WaitForOrderStatusAsync(openLong.Id, OrderStatus.Filled);

        // Partial close 4 SOL @ Bid=110 -> Realized PnL = +40, remaining Qty = 6, InitialMargin = 120
        marketData.UpdateQuote(new MarketQuote("SOLUSDT", 110m, 110.10m, 100m, 100m, DateTimeOffset.UtcNow));
        using var partialReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/portfolio/positions/SOLUSDT/close")
        {
            Content = JsonContent.Create(new ClosePositionRequest(CancelActiveOrders: false, Quantity: 4m))
        };
        partialReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        partialReq.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"pclose-{Guid.NewGuid():N}");
        var partialRes = await _client.SendAsync(partialReq);
        partialRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var partialBody = (await partialRes.Content.ReadFromJsonAsync<ClosePositionResponse>())!;
        partialBody.CloseOrder.Quantity.ShouldBe(4m);
        partialBody.CloseOrder.ReduceOnly.ShouldBeTrue();
        await WaitForOrderStatusAsync(partialBody.CloseOrder.Id, OrderStatus.Filled);

        var summary = await GetJsonAsync<PortfolioSummaryResponse>("/api/v1/portfolio", user.AccessToken);
        var pos = summary.OpenPositions.Single(p => p.Symbol == "SOLUSDT");
        pos.NetQuantity.ShouldBe(6m);
        pos.InitialMargin.ShouldBe(120m);
        pos.CumulativeRealizedPnl.ShouldBe(39.424m); // -0.4 open fee + 40 raw PnL - 0.176 close fee

        var rec = await GetJsonAsync<PortfolioReconciliationReport>("/api/v1/portfolio/reconciliation", user.AccessToken);
        rec.IsFullyReconciled.ShouldBeTrue();
        // 100,000 - 200 (lock) - 0.4 (open fee) + 80 (release margin for 4/10) + 40 (realized PnL) - 0.176 (close fee) = 99,919.424
        rec.AccountAvailable.ShouldBe(99_919.424m);
        rec.AccountPositionMargin.ShouldBe(120m);
        rec.AccountReserved.ShouldBe(0m);

        // Over-closing (> remaining 6) must be rejected with 422
        using var overReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/portfolio/positions/SOLUSDT/close")
        {
            Content = JsonContent.Create(new ClosePositionRequest(CancelActiveOrders: false, Quantity: 99m))
        };
        overReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        overReq.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"pover-{Guid.NewGuid():N}");
        var overRes = await _client.SendAsync(overReq);
        overRes.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    private async Task<T> GetJsonAsync<T>(string url, string accessToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<OrderResponse> PlaceOrderAsync(string accessToken, PlaceOrderRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"m6-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<OrderResponse>())!;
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

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"portfolio-{Guid.NewGuid():N}@tradecore.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
