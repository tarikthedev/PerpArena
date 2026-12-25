using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TradeCore.Api.Realtime;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Events;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.MarketData;
using TradeCore.Application.Modules.Orders;
using TradeCore.Application.Modules.Portfolio;
using TradeCore.Domain.Common;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Infrastructure.Persistence;
using TradeCore.IntegrationTests.Infrastructure;
using Xunit;

namespace TradeCore.IntegrationTests.Realtime;

public sealed class SignalRAndOutboxTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public SignalRAndOutboxTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task TradingHub_UnauthenticatedConnection_ShouldFailWith401Unauthorized()
    {
        await using var connection = CreateTradingHubConnection(accessToken: null);

        var ex = await Should.ThrowAsync<HttpRequestException>(() => connection.StartAsync());
        ex.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TradingHub_OrderPlaceAndFill_ShouldDeliverPostCommitOutboxEventsInOrderAndIsolateUsers()
    {
        var userA = await RegisterUserAsync();
        var userB = await RegisterUserAsync();

        var eventsA = new ConcurrentQueue<RealtimeEventEnvelope>();
        var eventsB = new ConcurrentQueue<RealtimeEventEnvelope>();

        await using var connA = CreateTradingHubConnection(userA.AccessToken);
        await using var connB = CreateTradingHubConnection(userB.AccessToken);

        RegisterAccountHandlers(connA, eventsA);
        RegisterAccountHandlers(connB, eventsB);

        await connA.StartAsync();
        await connB.StartAsync();

        // Inject fresh quote so Limit Buy 5 NEARUSDT @ 10 fills @ 8 asynchronously.
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();
        marketData.UpdateQuote(new MarketQuote("NEARUSDT", 7.99m, 8m, 50m, 50m, DateTimeOffset.UtcNow));

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest("NEARUSDT", OrderSide.Buy, OrderType.Limit, 5m, LimitPrice: 10m, Leverage: 5))
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
        req.Headers.Add(TradeCore.Api.Controllers.OrdersController.IdempotencyKeyHeader, $"sr-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Wait until all 4 event types arrive for User A.
        await WaitUntilAsync(() =>
        {
            var receivedTypes = eventsA.Select(e => e.EventType).ToHashSet();
            return receivedTypes.Contains(TradingEventTypes.OrderUpdated)
                && receivedTypes.Contains(TradingEventTypes.TradeExecuted)
                && receivedTypes.Contains(TradingEventTypes.BalanceUpdated)
                && receivedTypes.Contains(TradingEventTypes.PositionUpdated);
        }, timeoutSeconds: 5);

        // Verify strictly increasing SequenceNumbers
        var orderedA = eventsA.ToList();
        for (var i = 1; i < orderedA.Count; i++)
        {
            orderedA[i].SequenceNumber.ShouldBeGreaterThan(orderedA[i - 1].SequenceNumber);
        }

        // Verify TradeExecuted payload carries exact execution price 8
        var tradeEvent = orderedA.First(e => e.EventType == TradingEventTypes.TradeExecuted);
        tradeEvent.Data.GetProperty("executionPrice").GetDecimal().ShouldBe(8m);
        tradeEvent.Data.GetProperty("quantity").GetDecimal().ShouldBe(5m);

        // Verify User B received ZERO events from User A
        await Task.Delay(200);
        eventsB.ShouldBeEmpty();

        // Verify all outbox rows for User A are marked processed in PostgreSQL
        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
            var group = EventGroups.Account(userA.User.AccountId);
            var messages = await db.OutboxMessages.AsNoTracking().Where(m => m.TargetGroup == group).ToListAsync();
            messages.Count.ShouldBeGreaterThanOrEqualTo(4);
            messages.ShouldAllBe(m => m.ProcessedAt != null);
            messages.ShouldAllBe(m => m.RetryCount == 0);
        }

        // Verify TradingHub snapshot RPC for reconnect synchronization
        var snapshot = await connA.InvokeAsync<PortfolioSummaryResponse>("GetPortfolioSnapshot");
        snapshot.OpenPositionCount.ShouldBe(1);
        snapshot.OpenPositions[0].Symbol.ShouldBe("NEARUSDT");
        snapshot.OpenPositions[0].NetQuantity.ShouldBe(5m);
        snapshot.OpenPositions[0].AverageEntryPrice.ShouldBe(8m);
    }

    [Fact]
    public async Task TransactionalOutbox_WhenTransactionRollsBack_ShouldPersistZeroOutboxRowsAndEmitZeroSignalREvents()
    {
        var user = await RegisterUserAsync();
        var received = new ConcurrentQueue<RealtimeEventEnvelope>();

        await using var conn = CreateTradingHubConnection(user.AccessToken);
        RegisterAccountHandlers(conn, received);
        await conn.StartAsync();

        var rollbackMarker = $"rollback-{Guid.NewGuid():N}";

        await using (var scope = _factory.CreateAsyncScope())
        {
            var txRunner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
            var outboxWriter = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var result = await txRunner.ExecuteInTransactionAsync(async ct =>
            {
                outboxWriter.Enqueue(
                    TradingEventTypes.BalanceUpdated,
                    EventGroups.Account(user.User.AccountId),
                    new { marker = rollbackMarker },
                    DateTimeOffset.UtcNow);

                await uow.SaveChangesAsync(ct);

                // Force rollback after SaveChangesAsync!
                return Result.Failure(Error.BusinessRule("test.forced_rollback", "Simulated business failure."));
            });

            result.IsFailure.ShouldBeTrue();
        }

        // Give outbox dispatcher plenty of time to prove nothing leaks
        await Task.Delay(700);
        received.ShouldBeEmpty();

        await using (var verifyScope = _factory.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<TradeCoreDbContext>();
            var leakedCount = await db.OutboxMessages
                .AsNoTracking()
                .CountAsync(m => m.TargetGroup == EventGroups.Account(user.User.AccountId));
            leakedCount.ShouldBe(0);
        }
    }

    [Fact]
    public async Task MarketHub_SubscribeAndUnsubscribe_ShouldReceiveInitialSnapshotAndLiveQuoteUpdates()
    {
        var marketData = _factory.Services.GetRequiredService<IMarketDataProvider>();
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 89_990m, 90_000m, 10m, 10m, DateTimeOffset.UtcNow));

        var receivedQuotes = new ConcurrentQueue<MarketQuoteDto>();
        await using var conn = CreateMarketHubConnection();
        conn.On<MarketQuoteDto>("MarketQuoteUpdated", dto => receivedQuotes.Enqueue(dto));

        await conn.StartAsync();
        await conn.InvokeAsync("SubscribeSymbol", "btcusdt");

        // Initial snapshot upon subscribe
        await WaitUntilAsync(() => receivedQuotes.Any(q => q.AskPrice == 90_000m), timeoutSeconds: 5);

        // Live update broadcast
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 90_240m, 90_250m, 10m, 10m, DateTimeOffset.UtcNow));
        await WaitUntilAsync(() => receivedQuotes.Any(q => q.AskPrice == 90_250m), timeoutSeconds: 5);

        // Unsubscribe stops further quote pushes
        await conn.InvokeAsync("UnsubscribeSymbol", "BTCUSDT");
        marketData.UpdateQuote(new MarketQuote("BTCUSDT", 90_490m, 90_500m, 10m, 10m, DateTimeOffset.UtcNow));
        await Task.Delay(300);

        receivedQuotes.Any(q => q.AskPrice == 90_500m).ShouldBeFalse();
    }

    private HubConnection CreateTradingHubConnection(string? accessToken)
    {
        var url = new Uri(_factory.Server.BaseAddress, "/hubs/trading");
        return new HubConnectionBuilder()
            .WithUrl(url, options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.WebSocketFactory = async (context, ct) =>
                {
                    var wsClient = _factory.Server.CreateWebSocketClient();
                    return await wsClient.ConnectAsync(context.Uri, ct);
                };

                if (!string.IsNullOrEmpty(accessToken))
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .Build();
    }

    private HubConnection CreateMarketHubConnection()
    {
        var url = new Uri(_factory.Server.BaseAddress, "/hubs/market");
        return new HubConnectionBuilder()
            .WithUrl(url, options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.WebSocketFactory = async (context, ct) =>
                {
                    var wsClient = _factory.Server.CreateWebSocketClient();
                    return await wsClient.ConnectAsync(context.Uri, ct);
                };
            })
            .Build();
    }

    private static void RegisterAccountHandlers(HubConnection connection, ConcurrentQueue<RealtimeEventEnvelope> target)
    {
        connection.On<RealtimeEventEnvelope>(TradingEventTypes.OrderUpdated, env => target.Enqueue(env));
        connection.On<RealtimeEventEnvelope>(TradingEventTypes.TradeExecuted, env => target.Enqueue(env));
        connection.On<RealtimeEventEnvelope>(TradingEventTypes.BalanceUpdated, env => target.Enqueue(env));
        connection.On<RealtimeEventEnvelope>(TradingEventTypes.PositionUpdated, env => target.Enqueue(env));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutSeconds)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Condition was not satisfied within {timeoutSeconds} seconds.");
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var res = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"rt-{Guid.NewGuid():N}@tradecore.test", "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
