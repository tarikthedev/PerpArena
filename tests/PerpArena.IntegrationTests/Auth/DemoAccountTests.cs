using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Shouldly;
using PerpArena.Application.Modules.Analytics;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.Portfolio;
using PerpArena.Application.Modules.Social;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Auth;

public sealed class DemoAccountTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly HttpClient _client;

    public DemoAccountTests(ApiWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PostAuthDemo_SeedsRealisticPortfolioFriendsAnalyticsAndReconciles()
    {
        var firstRes = await _client.PostAsync("/api/v1/auth/demo", content: null);
        firstRes.StatusCode.ShouldBe(HttpStatusCode.OK, await firstRes.Content.ReadAsStringAsync());
        var demoAuth = (await firstRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        demoAuth.AccessToken.ShouldNotBeNullOrWhiteSpace();
        demoAuth.User.Email.ShouldBe("demo@perparena.app");

        // Portfolio has 2 live open positions with attached TP/SL orders
        var portfolio = await GetAsync<PortfolioSummaryResponse>("/api/v1/portfolio", demoAuth.AccessToken);
        portfolio.OpenPositions.Count.ShouldBeGreaterThanOrEqualTo(2);
        portfolio.OpenPositions.Any(p => p.TakeProfitPrice.HasValue && p.StopLossPrice.HasValue).ShouldBeTrue();

        // Personal analytics has 15+ closed trades, non-empty equity curve, Consistent Trader profile
        var myAnalytics = await GetAsync<MyAnalyticsResponse>("/api/v1/portfolio/analytics", demoAuth.AccessToken);
        var overview = myAnalytics.Overview;
        overview.ClosedTradesCount.ShouldBeGreaterThanOrEqualTo(15);
        overview.EquityCurve.Count.ShouldBeGreaterThan(10);
        overview.TraderStyle.ShouldBe("Consistent Trader");

        // Leaderboard has Demo + 4 accepted friends
        var leaderboard = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", demoAuth.AccessToken);
        leaderboard.Count.ShouldBeGreaterThanOrEqualTo(5);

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
        requests.Incoming.Count.ShouldBeGreaterThanOrEqualTo(1);

        // All 5 financial invariants reconcile on the seeded demo account!
        var recon = await GetAsync<PortfolioReconciliationReport>("/api/v1/portfolio/reconciliation", demoAuth.AccessToken);
        recon.IsFullyReconciled.ShouldBeTrue();
        recon.LedgerMatchesAccount.ShouldBeTrue();
        recon.OrderReservesMatchAccount.ShouldBeTrue();
        recon.PositionMarginMatchesAccount.ShouldBeTrue();

        // Second login is idempotent and preserves exact leaderboard count
        var secondRes = await _client.PostAsync("/api/v1/auth/demo", content: null);
        secondRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var secondAuth = (await secondRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        var lb2 = await GetAsync<List<LeaderboardEntryDto>>("/api/v1/social/leaderboard", secondAuth.AccessToken);
        lb2.Count.ShouldBe(leaderboard.Count);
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
