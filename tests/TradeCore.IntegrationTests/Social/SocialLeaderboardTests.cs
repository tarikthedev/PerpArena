using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.Orders;
using TradeCore.Application.Modules.Social;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Infrastructure.Persistence;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests.Social;

public sealed class SocialLeaderboardTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public SocialLeaderboardTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task FriendRequestFlow_ShouldEnforceSelfDuplicateIdorAndAcceptCleanly()
    {
        var aliceEmail = $"alice-{Guid.NewGuid():N}@tradecore.test";
        var bobEmail = $"bob-{Guid.NewGuid():N}@tradecore.test";
        var charlieEmail = $"charlie-{Guid.NewGuid():N}@tradecore.test";

        var alice = await RegisterUserAsync(aliceEmail);
        var bob = await RegisterUserAsync(bobEmail);
        var charlie = await RegisterUserAsync(charlieEmail);

        // Cannot friend self -> 400
        var selfRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/social/friends/requests", alice.AccessToken, new SendFriendRequestDto(aliceEmail));
        selfRes.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Alice sends request to Bob -> 201
        var reqRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/social/friends/requests", alice.AccessToken, new SendFriendRequestDto(bobEmail));
        reqRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await reqRes.Content.ReadFromJsonAsync<FriendRequestItemDto>())!;

        // Duplicate request -> 409
        var dupRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/social/friends/requests", alice.AccessToken, new SendFriendRequestDto(bobEmail));
        dupRes.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Charlie cannot accept Alice -> Bob request (IDOR protection -> 403)
        var idorRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/social/friends/requests/{created.FriendshipId}/accept", charlie.AccessToken);
        idorRes.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Bob sees incoming request
        var bobPending = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/social/friends/requests", bob.AccessToken);
        bobPending.StatusCode.ShouldBe(HttpStatusCode.OK);
        var pendingBody = (await bobPending.Content.ReadFromJsonAsync<FriendRequestsResponse>())!;
        pendingBody.Incoming.Count.ShouldBe(1);
        pendingBody.Incoming[0].FriendshipId.ShouldBe(created.FriendshipId);

        // Bob accepts -> 204
        var acceptRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/social/friends/requests/{created.FriendshipId}/accept", bob.AccessToken);
        acceptRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Unfriend removes friendship
        var removeRes = await SendAuthorizedAsync(HttpMethod.Delete, $"/api/v1/social/friends/{created.FriendshipId}", alice.AccessToken);
        removeRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var boardRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/social/leaderboard", alice.AccessToken);
        var board = (await boardRes.Content.ReadFromJsonAsync<List<LeaderboardEntryDto>>())!;
        board.Count.ShouldBe(1);
        board[0].IsCurrentUser.ShouldBeTrue();
    }

    [Fact]
    public async Task LiveLeaderboard_ShouldRankByLiveUnrealizedPnlWithoutLeakingPositions()
    {
        var aliceEmail = $"lb-alice-{Guid.NewGuid():N}@tradecore.test";
        var bobEmail = $"lb-bob-{Guid.NewGuid():N}@tradecore.test";
        var alice = await RegisterUserAsync(aliceEmail);
        var bob = await RegisterUserAsync(bobEmail);

        // Establish friendship
        var reqRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/social/friends/requests", alice.AccessToken, new SendFriendRequestDto(bobEmail));
        var created = (await reqRes.Content.ReadFromJsonAsync<FriendRequestItemDto>())!;
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/social/friends/requests/{created.FriendshipId}/accept", bob.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Alice goes Long 100 LINK @ 20 (5x)
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();
        marketData.UpdateQuote(new MarketQuote("LINKUSDT", 19.99m, 20m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 20m));
        var orderRes = await PlaceOrderAsync(alice.AccessToken, new PlaceOrderRequest("LINKUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 20m, Leverage: 5));
        await WaitForOrderFilledAsync(orderRes.Id);

        // Price pumps to 25 -> Alice has +500 Unrealized PnL (+0.50% ROI)
        marketData.UpdateQuote(new MarketQuote("LINKUSDT", 24.99m, 25.01m, 500m, 500m, DateTimeOffset.UtcNow, MarkPrice: 25m));

        // Bob inspects leaderboard
        var rawRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/social/leaderboard", bob.AccessToken);
        rawRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await rawRes.Content.ReadAsStringAsync();

        // Privacy guarantee: response MUST NOT expose position/symbol/entry/order fields
        using var doc = JsonDocument.Parse(json);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            row.TryGetProperty("symbol", out _).ShouldBeFalse();
            row.TryGetProperty("netQuantity", out _).ShouldBeFalse();
            row.TryGetProperty("averageEntryPrice", out _).ShouldBeFalse();
            row.TryGetProperty("openPositions", out _).ShouldBeFalse();
        }

        var board = JsonSerializer.Deserialize<List<LeaderboardEntryDto>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        board.Count.ShouldBe(2);
        board[0].Rank.ShouldBe(1);
        board[0].UserId.ShouldBe(alice.User.UserId);
        board[0].IsInMarket.ShouldBeTrue();
        board[0].UnrealizedPnl.ShouldBe(500m);
        board[0].TotalPnl.ShouldBe(499.2m); // 500 unrealized - 0.8 open fee
        board[0].ReturnPercent.ShouldBe(0.50m);
        board[1].Rank.ShouldBe(2);
        board[1].UserId.ShouldBe(bob.User.UserId);
        board[1].IsInMarket.ShouldBeFalse();
    }

    private async Task WaitForOrderFilledAsync(Guid orderId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var scope = _factory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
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
        req.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"soc-{Guid.NewGuid():N}");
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
