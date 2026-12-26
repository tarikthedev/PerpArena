using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Modules.Analytics;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.Portfolio;
using PerpArena.Application.Modules.Social;
using PerpArena.Infrastructure.Persistence;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Auth;

public sealed class DemoAccountTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public DemoAccountTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PostAuthDemo_CreatesIsolatedReconciledSandboxWithFriendsAndAnalytics()
    {
        var demoAuth = await StartDemoAsync();
        demoAuth.AccessToken.ShouldNotBeNullOrWhiteSpace();
        demoAuth.User.Email.ShouldStartWith("demo-");
        demoAuth.User.Email.ShouldEndWith("@sandbox.perparena.app");

        // Portfolio has 2 live open positions with attached TP/SL orders
        var portfolio = await GetAsync<PortfolioSummaryResponse>("/api/v1/portfolio", demoAuth.AccessToken);
        portfolio.OpenPositions.Count.ShouldBeGreaterThanOrEqualTo(2);
        portfolio.OpenPositions.Any(p => p.TakeProfitPrice.HasValue && p.StopLossPrice.HasValue).ShouldBeTrue();

        // Personal analytics has 18 closed trades, non-empty equity curve, Consistent Trader profile
        var myAnalytics = await GetAsync<MyAnalyticsResponse>("/api/v1/portfolio/analytics", demoAuth.AccessToken);
        myAnalytics.Overview.ClosedTradesCount.ShouldBe(18);
        myAnalytics.Overview.EquityCurve.Count.ShouldBeGreaterThan(10);
        myAnalytics.Overview.TraderStyle.ShouldBe("Consistent Trader");

        // Leaderboard has Demo + 4 accepted friends
        var leaderboard = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", demoAuth.AccessToken);
        leaderboard.Count.ShouldBe(5);

        // Friends analytics exposes Single-Trade Spike showcase and leaks zero position fields
        var socialRaw = await GetRawAsync("/api/v1/social/analytics", demoAuth.AccessToken);
        socialRaw.ShouldNotContain("averageEntryPrice");
        socialRaw.ShouldNotContain("liquidationPrice");
        socialRaw.ShouldNotContain("symbolBreakdown");
        var socialAnalytics = System.Text.Json.JsonSerializer.Deserialize<List<PerformanceAnalyticsDto>>(
            socialRaw,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        socialAnalytics.Any(a => a.TraderStyle == "Single-Trade Spike").ShouldBeTrue();

        // Incoming friend request exists
        var requests = await GetAsync<FriendRequestsResponse>("/api/v1/social/friends/requests", demoAuth.AccessToken);
        requests.Incoming.Count.ShouldBe(1);

        // All 5 financial invariants reconcile on the ephemeral demo sandbox
        var recon = await GetAsync<PortfolioReconciliationReport>("/api/v1/portfolio/reconciliation", demoAuth.AccessToken);
        recon.IsFullyReconciled.ShouldBeTrue();
        recon.LedgerMatchesAccount.ShouldBeTrue();
        recon.OrderReservesMatchAccount.ShouldBeTrue();
        recon.PositionMarginMatchesAccount.ShouldBeTrue();
    }

    [Fact]
    public async Task ConcurrentDemoUsers_AreCompletelyIsolatedFromEachOther()
    {
        var userA = await StartDemoAsync();
        var userB = await StartDemoAsync();

        userA.User.UserId.ShouldNotBe(userB.User.UserId);
        userA.User.AccountId.ShouldNotBe(userB.User.AccountId);
        userA.User.Email.ShouldNotBe(userB.User.Email);

        // User A accepts Elena's incoming friend request and clears TP/SL on BTCUSDT
        var reqsA = await GetAsync<FriendRequestsResponse>("/api/v1/social/friends/requests", userA.AccessToken);
        reqsA.Incoming.Count.ShouldBe(1);
        await PostAsync($"/api/v1/social/friends/requests/{reqsA.Incoming[0].FriendshipId}/accept", userA.AccessToken, null);
        await PostAsync("/api/v1/portfolio/positions/BTCUSDT/tp-sl", userA.AccessToken, new SetPositionTpSlRequest(null, null));

        var lbA = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", userA.AccessToken);
        lbA.Count.ShouldBe(6);

        // User B must be 100% unaffected: still 1 pending request, 5 leaderboard entries, untouched TP/SL
        var reqsB = await GetAsync<FriendRequestsResponse>("/api/v1/social/friends/requests", userB.AccessToken);
        reqsB.Incoming.Count.ShouldBe(1);

        var lbB = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", userB.AccessToken);
        lbB.Count.ShouldBe(5);

        var portB = await GetAsync<PortfolioSummaryResponse>("/api/v1/portfolio", userB.AccessToken);
        var btcB = portB.OpenPositions.Single(p => p.Symbol == "BTCUSDT");
        btcB.TakeProfitPrice.ShouldNotBeNull();
        btcB.StopLossPrice.ShouldNotBeNull();
    }

    [Fact]
    public async Task DemoUser_LogoutAndReEnterDemo_StartsCompletelyFreshAndCleansUpOldSession()
    {
        var demo1 = await StartDemoAsync();

        // Mutate state in Demo #1: accept friend request + clear BTCUSDT TP/SL
        var reqs1 = await GetAsync<FriendRequestsResponse>("/api/v1/social/friends/requests", demo1.AccessToken);
        await PostAsync($"/api/v1/social/friends/requests/{reqs1.Incoming[0].FriendshipId}/accept", demo1.AccessToken, null);
        await PostAsync("/api/v1/portfolio/positions/BTCUSDT/tp-sl", demo1.AccessToken, new SetPositionTpSlRequest(null, null));

        // Logout Demo #1 -> should immediately destroy its sandbox rows in PostgreSQL
        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new LogoutRequest(demo1.RefreshToken))
        })
        {
            logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", demo1.AccessToken);
            var logoutRes = await _client.SendAsync(logoutReq);
            logoutRes.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            (await db.Users.AsNoTracking().AnyAsync(u => u.Id == demo1.User.UserId)).ShouldBeFalse();
            (await db.TradingAccounts.AsNoTracking().AnyAsync(a => a.Id == demo1.User.AccountId)).ShouldBeFalse();
        }

        // Re-enter demo -> brand-new untouched sandbox
        var demo2 = await StartDemoAsync();
        demo2.User.UserId.ShouldNotBe(demo1.User.UserId);

        var reqs2 = await GetAsync<FriendRequestsResponse>("/api/v1/social/friends/requests", demo2.AccessToken);
        reqs2.Incoming.Count.ShouldBe(1);

        var lb2 = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", demo2.AccessToken);
        lb2.Count.ShouldBe(5);

        var port2 = await GetAsync<PortfolioSummaryResponse>("/api/v1/portfolio", demo2.AccessToken);
        var btc2 = port2.OpenPositions.Single(p => p.Symbol == "BTCUSDT");
        btc2.TakeProfitPrice.ShouldNotBeNull();
        btc2.StopLossPrice.ShouldNotBeNull();
    }

    private async Task<AuthResponse> StartDemoAsync()
    {
        var res = await _client.PostAsync("/api/v1/auth/demo", content: null);
        res.StatusCode.ShouldBe(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private async Task PostAsync(string path, string token, object? body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = body is null ? null : JsonContent.Create(body)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.IsSuccessStatusCode.ShouldBeTrue(await res.Content.ReadAsStringAsync());
    }

    private async Task<T> GetAsync<T>(string path, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<string> GetRawAsync(string path, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await res.Content.ReadAsStringAsync();
    }
}
