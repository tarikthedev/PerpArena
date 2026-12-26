using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Analytics;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.Orders;
using PerpArena.Application.Modules.Social;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Infrastructure.Persistence;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Social;

public sealed class PerformanceAnalyticsTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public PerformanceAnalyticsTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task AnalyticsEndpoints_ShouldComputeSkillVsSpike_EnforcePrivacyAndFriendAuthorization()
    {
        var aliceEmail = $"an-alice-{Guid.NewGuid():N}@perparena.test";
        var bobEmail = $"an-bob-{Guid.NewGuid():N}@perparena.test";
        var charlieEmail = $"an-charlie-{Guid.NewGuid():N}@perparena.test";

        var alice = await RegisterUserAsync(aliceEmail);
        var bob = await RegisterUserAsync(bobEmail);
        var charlie = await RegisterUserAsync(charlieEmail);

        // Alice and Bob become accepted friends; Charlie is NOT friends with either.
        var reqRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/social/friends/requests", alice.AccessToken, new SendFriendRequestDto(bobEmail));
        reqRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await reqRes.Content.ReadFromJsonAsync<FriendRequestItemDto>())!;
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/social/friends/requests/{created.FriendshipId}/accept", bob.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();

        // Alice executes 3 closed trades on LINKUSDT with balanced profits.
        for (var i = 0; i < 3; i++)
        {
            marketData.UpdateQuote(new MarketQuote("LINKUSDT", 19.99m, 20m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 20m));
            var buy = await PlaceOrderAsync(alice.AccessToken, new PlaceOrderRequest("LINKUSDT", OrderSide.Buy, OrderType.Limit, 50m, LimitPrice: 20m, Leverage: 5));
            await WaitForOrderFilledAsync(buy.Id);

            marketData.UpdateQuote(new MarketQuote("LINKUSDT", 22m, 22.01m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 22m));
            var sell = await PlaceOrderAsync(alice.AccessToken, new PlaceOrderRequest("LINKUSDT", OrderSide.Sell, OrderType.Limit, 50m, LimitPrice: 22m, ReduceOnly: true));
            await WaitForOrderFilledAsync(sell.Id);
        }

        // Bob hits 1 big trade on AVAXUSDT.
        marketData.UpdateQuote(new MarketQuote("AVAXUSDT", 49.99m, 50m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 50m));
        var bobBuy = await PlaceOrderAsync(bob.AccessToken, new PlaceOrderRequest("AVAXUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 50m, Leverage: 10));
        await WaitForOrderFilledAsync(bobBuy.Id);

        marketData.UpdateQuote(new MarketQuote("AVAXUSDT", 65m, 65.01m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 65m));
        var bobSell = await PlaceOrderAsync(bob.AccessToken, new PlaceOrderRequest("AVAXUSDT", OrderSide.Sell, OrderType.Limit, 100m, LimitPrice: 65m, ReduceOnly: true));
        await WaitForOrderFilledAsync(bobSell.Id);

        // 1. Alice's owner analytics include symbol breakdown, directional stats, recent trades, and non-zero commission fees.
        var myRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/portfolio/analytics", alice.AccessToken);
        myRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var myAnalytics = (await myRes.Content.ReadFromJsonAsync<MyAnalyticsResponse>())!;
        myAnalytics.Overview.ClosedTradesCount.ShouldBe(3);
        myAnalytics.Overview.TotalFeesPaid.ShouldBeGreaterThan(0m);
        myAnalytics.Overview.EquityCurve.Count.ShouldBeGreaterThanOrEqualTo(2);
        myAnalytics.LongStats.ClosedTrades.ShouldBe(3);
        myAnalytics.SymbolBreakdown.Single().Symbol.ShouldBe("LINKUSDT");
        myAnalytics.RecentTrades.Count.ShouldBe(6);

        // 2. Social analytics are strictly privacy-safe and expose skill vs single-trade luck metrics.
        var socialRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/social/analytics", alice.AccessToken);
        socialRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rawJson = await socialRes.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(rawJson);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            row.TryGetProperty("symbol", out _).ShouldBeFalse();
            row.TryGetProperty("symbolBreakdown", out _).ShouldBeFalse();
            row.TryGetProperty("recentTrades", out _).ShouldBeFalse();
            row.TryGetProperty("netQuantity", out _).ShouldBeFalse();
            row.TryGetProperty("averageEntryPrice", out _).ShouldBeFalse();
            row.TryGetProperty("openPositions", out _).ShouldBeFalse();
            row.TryGetProperty("leverage", out _).ShouldBeFalse();
        }

        var socialList = JsonSerializer.Deserialize<List<PerformanceAnalyticsDto>>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        socialList.Count.ShouldBe(2);
        var bobRow = socialList.Single(x => x.UserId == bob.User.UserId);
        var aliceRow = socialList.Single(x => x.UserId == alice.User.UserId);

        bobRow.ClosedTradesCount.ShouldBe(1);
        bobRow.TopTradeSharePercent.ShouldBe(100m);
        bobRow.TraderStyle.ShouldBe("Early Sample");

        aliceRow.ClosedTradesCount.ShouldBe(3);
        aliceRow.TopTradeSharePercent.ShouldBeLessThan(40m);
        aliceRow.TraderStyle.ShouldBe("Disciplined Grinder");

        // 3. Charlie (not friends with Alice) is forbidden from reading Alice's analytics.
        var forbiddenRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/social/analytics/{alice.User.UserId}", charlie.AccessToken);
        forbiddenRes.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task WaitForOrderFilledAsync(Guid orderId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var scope = _factory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            var status = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
            if (status == OrderStatus.Filled) return;
            await Task.Delay(50);
        }

        throw new TimeoutException($"Order '{orderId}' did not fill in time.");
    }

    private async Task<OrderResponse> PlaceOrderAsync(string accessToken, PlaceOrderRequest request)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(request)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"pa-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        HttpMethod method, string url, string accessToken, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null) req.Content = JsonContent.Create(body);
        return await _client.SendAsync(req);
    }

    private async Task<AuthResponse> RegisterUserAsync(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
