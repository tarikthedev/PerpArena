using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.Accounts;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.MarketData;
using TradeCore.Application.Modules.Orders;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests.Orders;

public sealed class OrderManagementTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public OrderManagementTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task InstrumentsEndpoint_ShouldReturn20LiveFuturesInstrumentsAndMarkPrice()
    {
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();
        var quoteTime = DateTimeOffset.UtcNow;
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 49_999.0m, 50_000.0m, 10m, 10m, quoteTime));
        marketData.UpdateMarkPrice("BTCUSDT", 49_999.5m, 49_998.0m, 0.0001m, quoteTime.AddHours(4), quoteTime);

        var listRes = await _client.GetAsync("/api/v1/instruments");
        listRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var list = (await listRes.Content.ReadFromJsonAsync<List<InstrumentResponse>>())!;
        list.Count.ShouldBe(20);

        var btcRes = await _client.GetAsync("/api/v1/instruments/btcusdt");
        btcRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var btc = (await btcRes.Content.ReadFromJsonAsync<InstrumentResponse>())!;
        btc.Symbol.ShouldBe("BTCUSDT");
        btc.MaxLeverage.ShouldBe(20);
        btc.LatestQuote.ShouldNotBeNull();
        btc.LatestQuote.MarkPrice.ShouldBe(49_999.5m);
        btc.LatestQuote.FundingRate.ShouldBe(0.0001m);
    }

    [Fact]
    public async Task PlaceAndCancelLeveragedLimitShortOrder_ShouldReserveMarginReplayAndReconcile()
    {
        var user = await RegisterUserAsync();
        var placeKey = $"short-{Guid.NewGuid():N}";
        // Sell Short 10 ETH @ 3,000 with 10x leverage => margin 3,000 + fee 12 (0.04% of 30,000) = 3,012
        var placeBody = new PlaceOrderRequest("ETHUSDT", OrderSide.Sell, OrderType.Limit, 10m, LimitPrice: 3_000m, Leverage: 10);

        var placeRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/orders", user.AccessToken, placeBody, placeKey);
        placeRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await placeRes.Content.ReadFromJsonAsync<OrderResponse>())!;
        created.Status.ShouldBe("Open");
        created.Side.ShouldBe("Sell");
        created.Leverage.ShouldBe(10);
        created.InitialReservedAmount.ShouldBe(3_012m);

        // Idempotent replay
        var replayRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/orders", user.AccessToken, placeBody, placeKey);
        replayRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        replayRes.Headers.Contains("Idempotency-Replayed").ShouldBeTrue();

        // Payload mismatch (different leverage!) -> 422
        var mismatchBody = new PlaceOrderRequest("ETHUSDT", OrderSide.Sell, OrderType.Limit, 10m, LimitPrice: 3_000m, Leverage: 5);
        var mismatchRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/orders", user.AccessToken, mismatchBody, placeKey);
        mismatchRes.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        var accountMid = await GetMyAccountAsync(user.AccessToken);
        accountMid.AvailableBalance.ShouldBe(96_988m);
        accountMid.ReservedBalance.ShouldBe(3_012m);

        var cancelRes = await SendAuthorizedAsync(HttpMethod.Delete, $"/api/v1/orders/{created.Id}", user.AccessToken, null, $"c-{Guid.NewGuid():N}");
        cancelRes.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var scope = _factory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var rec = await repo.GetReconciliationReportAsync(user.User.AccountId);
        rec.ShouldNotBeNull();
        rec.AccountAvailable.ShouldBe(100_000m);
        rec.AccountReserved.ShouldBe(0m);
        rec.IsBalanced.ShouldBeTrue();
    }

    [Fact]
    public async Task ConcurrentMarginRace_20LeveragedOrders_ShouldNeverExceedCrossMargin()
    {
        var user = await RegisterUserAsync();
        // Each Limit Buy 20 ETH @ 2,000 at 2x leverage requires 20,000 margin + 16 fee (0.04% of 40,000) = 20,016.
        // With 100,000 USD balance, at most 4 orders can succeed (4 * 20,016 = 80,064)!
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 12).Select(async i =>
        {
            await startGate.Task;
            return await SendAuthorizedAsync(
                HttpMethod.Post,
                "/api/v1/orders",
                user.AccessToken,
                new PlaceOrderRequest("ETHUSDT", OrderSide.Buy, OrderType.Limit, 20m, LimitPrice: 2_000m, Leverage: 2),
                $"margin-race-{i}-{Guid.NewGuid():N}");
        }).ToArray();

        startGate.SetResult();
        var responses = await Task.WhenAll(tasks);

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(4);
        responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity).ShouldBe(8);
    }

    [Fact]
    public async Task ReduceOnlyWithoutPosition_ShouldBeRejectedWith422()
    {
        var user = await RegisterUserAsync();
        var res = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/orders",
            user.AccessToken,
            new PlaceOrderRequest("SOLUSDT", OrderSide.Sell, OrderType.Limit, 1m, LimitPrice: 100m, ReduceOnly: true),
            $"ro-{Guid.NewGuid():N}");
        res.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task CrossUserIdor_UserBCannotReadOrCancelUserAOrder()
    {
        var userA = await RegisterUserAsync();
        var userB = await RegisterUserAsync();

        var placeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/orders",
            userA.AccessToken,
            new PlaceOrderRequest("ADAUSDT", OrderSide.Buy, OrderType.Limit, 100m, LimitPrice: 0.50m, Leverage: 5),
            $"idor-a-{Guid.NewGuid():N}");
        placeRes.StatusCode.ShouldBe(HttpStatusCode.Created);
        var orderA = (await placeRes.Content.ReadFromJsonAsync<OrderResponse>())!;

        (await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/orders/{orderA.Id}", userB.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await SendAuthorizedAsync(HttpMethod.Delete, $"/api/v1/orders/{orderA.Id}", userB.AccessToken, null, $"c-{Guid.NewGuid():N}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        HttpMethod method, string url, string accessToken, object? body = null, string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (idempotencyKey is not null)
        {
            req.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, idempotencyKey);
        }
        if (body is not null) req.Content = JsonContent.Create(body);
        return await _client.SendAsync(req);
    }

    private async Task<AccountSummaryResponse> GetMyAccountAsync(string accessToken)
    {
        var res = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/accounts/me", accessToken);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<AccountSummaryResponse>())!;
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"orders-{Guid.NewGuid():N}@tradecore.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
