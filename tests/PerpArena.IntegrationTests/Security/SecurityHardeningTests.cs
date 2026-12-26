using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.Orders;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Security;

public sealed class SecurityHardeningTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public SecurityHardeningTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task SecurityHeaders_ShouldBePresentAndDisableCachingOnPrivateEndpoints()
    {
        var user = await RegisterUserAsync(_client);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/accounts/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        var res = await _client.SendAsync(req);

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        res.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        res.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        res.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        res.Headers.GetValues("X-Permitted-Cross-Domain-Policies").ShouldBe(["none"]);
        res.Headers.Contains("Permissions-Policy").ShouldBeTrue();
        res.Headers.CacheControl?.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Cors_ShouldAllowWhitelistedOriginWithCredentialsAndBlockUntrustedOrigin()
    {
        using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/instruments");
        allowedReq.Headers.Add("Origin", "http://localhost:5173");
        var allowedRes = await _client.SendAsync(allowedReq);

        allowedRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        allowedRes.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe(["http://localhost:5173"]);
        allowedRes.Headers.GetValues("Access-Control-Allow-Credentials").ShouldBe(["true"]);

        using var blockedReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/instruments");
        blockedReq.Headers.Add("Origin", "https://evil.example.com");
        var blockedRes = await _client.SendAsync(blockedReq);

        blockedRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        blockedRes.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Fact]
    public async Task RateLimiting_AuthEndpoint_ShouldReturn429ProblemDetailsWhenLimitExceeded()
    {
        using var limitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:AuthPermitLimit"] = "3",
                    ["RateLimiting:AuthWindowSeconds"] = "60",
                    ["MarketData:EnableMatchingHost"] = "false",
                    ["Outbox:Enabled"] = "false"
                });
            });
        });

        using var client = limitedFactory.CreateClient();
        var payload = new LoginRequest("nonexistent@perparena.test", "WrongPass1");

        for (var i = 0; i < 3; i++)
        {
            var res = await client.PostAsJsonAsync("/api/v1/auth/login", payload);
            res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var throttled = await client.PostAsJsonAsync("/api/v1/auth/login", payload);
        throttled.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        throttled.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        throttled.Headers.Contains("Retry-After").ShouldBeTrue();

        using var doc = JsonDocument.Parse(await throttled.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().ShouldBe("rate_limit.exceeded");
    }

    [Fact]
    public async Task RateLimiting_TradingEndpoint_ShouldEnforcePerAccountTokenBucketIndependently()
    {
        using var limitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:TradingTokenLimit"] = "2",
                    ["RateLimiting:TradingReplenishPerPeriod"] = "1",
                    ["RateLimiting:TradingReplenishmentPeriodSeconds"] = "60",
                    ["MarketData:EnableMatchingHost"] = "false",
                    ["Outbox:Enabled"] = "false"
                });
            });
        });

        var marketData = limitedFactory.Services.GetRequiredService<IMarketDataProvider>();
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 49_990m, 50_000m, 100m, 100m, DateTimeOffset.UtcNow));

        using var client = limitedFactory.CreateClient();
        var userA = await RegisterUserAsync(client);
        var userB = await RegisterUserAsync(client);

        // User A consumes both tokens (2 x 201 Created)
        (await PlaceLimitOrderAsync(client, userA.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await PlaceLimitOrderAsync(client, userA.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Created);

        // User A's 3rd order -> 429 Too Many Requests
        var throttledA = await PlaceLimitOrderAsync(client, userA.AccessToken);
        throttledA.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        using (var doc = JsonDocument.Parse(await throttledA.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("code").GetString().ShouldBe("rate_limit.exceeded");
        }

        // User B has an independent token bucket -> still succeeds with 201 Created!
        (await PlaceLimitOrderAsync(client, userB.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task SwaggerOpenApi_ShouldExposeAllCoreRoutesAndBearerSecurityScheme()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        string[] expectedPaths =
        [
            "/api/v1/system/info",
            "/api/v1/auth/register",
            "/api/v1/auth/login",
            "/api/v1/auth/refresh",
            "/api/v1/auth/logout",
            "/api/v1/auth/me",
            "/api/v1/accounts/me",
            "/api/v1/accounts/me/ledger",
            "/api/v1/instruments",
            "/api/v1/instruments/{symbol}",
            "/api/v1/orders",
            "/api/v1/orders/{orderId}",
            "/api/v1/portfolio",
            "/api/v1/portfolio/positions",
            "/api/v1/portfolio/positions/{symbol}/close",
            "/api/v1/portfolio/trades",
            "/api/v1/portfolio/reconciliation"
        ];

        foreach (var path in expectedPaths)
        {
            paths.TryGetProperty(path, out _).ShouldBeTrue($"Expected OpenAPI path '{path}' to exist.");
        }

        var schemes = document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        schemes.TryGetProperty("Bearer", out _).ShouldBeTrue();
    }

    private static async Task<HttpResponseMessage> PlaceLimitOrderAsync(HttpClient client, string accessToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest("BTCUSDT", OrderSide.Buy, OrderType.Limit, 0.01m, LimitPrice: 40_000m, Leverage: 5))
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add(PerpArena.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"rl-{Guid.NewGuid():N}");
        return await client.SendAsync(req);
    }

    private static async Task<AuthResponse> RegisterUserAsync(HttpClient client)
    {
        var res = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"sec-{Guid.NewGuid():N}@perparena.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
