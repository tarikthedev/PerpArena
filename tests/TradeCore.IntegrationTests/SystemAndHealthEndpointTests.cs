using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using TradeCore.Api.Controllers;
using TradeCore.Api.Middleware;
using TradeCore.Application.Modules.MarketData;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests;

public sealed class SystemAndHealthEndpointTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly HttpClient _client;

    public SystemAndHealthEndpointTests(ApiWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task HealthLive_ShouldReturnOk()
    {
        var response = await _client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HealthReady_ShouldReturnOk_WhenPostgreSqlIsReachable()
    {
        var response = await _client.GetAsync("/health/ready");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldBe("Healthy");
    }

    [Fact]
    public async Task SystemInfo_ShouldReturnServiceMetadataAndCorrelationId()
    {
        var response = await _client.GetAsync("/api/v1/system/info");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains(CorrelationIdMiddleware.HeaderName).ShouldBeTrue();

        var payload = await response.Content.ReadFromJsonAsync<SystemInfoResponse>();
        payload.ShouldNotBeNull();
        payload.Service.ShouldBe("TradeCoreEngine");
        payload.Environment.ShouldBe("Development");
    }

    [Fact]
    public async Task SystemInfo_ShouldEchoIncomingCorrelationId()
    {
        const string expectedCorrelationId = "milestone0-trace-check";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/info");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, expectedCorrelationId);

        var response = await _client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).ShouldBe([expectedCorrelationId]);
    }

    [Fact]
    public async Task SwaggerJson_ShouldBeValidAndIncludeSystemInfoEndpoint()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var content = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(content);
        var paths = document.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/v1/system/info", out _).ShouldBeTrue();
        paths.TryGetProperty("/api/v1/instruments/{symbol}/candles", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task InstrumentCandles_ShouldReturnOrderedValidOhlcCandles()
    {
        var response = await _client.GetAsync("/api/v1/instruments/BTCUSDT/candles?interval=1m&limit=30");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var payload = await response.Content.ReadFromJsonAsync<InstrumentCandlesResponse>();
        payload.ShouldNotBeNull();
        payload.Symbol.ShouldBe("BTCUSDT");
        payload.Interval.ShouldBe("1m");
        payload.Candles.Count.ShouldBe(30);

        for (var i = 0; i < payload.Candles.Count; i++)
        {
            var candle = payload.Candles[i];
            candle.Open.ShouldBeGreaterThan(0m);
            candle.Low.ShouldBeGreaterThan(0m);
            candle.High.ShouldBeGreaterThanOrEqualTo(Math.Max(candle.Open, candle.Close));
            candle.Low.ShouldBeLessThanOrEqualTo(Math.Min(candle.Open, candle.Close));
            if (i > 0)
            {
                candle.TimeUnixSeconds.ShouldBeGreaterThan(payload.Candles[i - 1].TimeUnixSeconds);
            }
        }
    }

    [Fact]
    public async Task InstrumentCandles_ShouldRejectInvalidIntervalAndUnknownSymbol()
    {
        var invalidIntervalResponse = await _client.GetAsync("/api/v1/instruments/BTCUSDT/candles?interval=7m&limit=30");
        invalidIntervalResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var missingSymbolResponse = await _client.GetAsync("/api/v1/instruments/DOESNOTEXIST/candles?interval=1m&limit=30");
        missingSymbolResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
