using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Modules.Accounts;
using PerpArena.Application.Modules.Auth;
using PerpArena.Domain.Accounts;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Accounts;

public sealed class FinancialCoreConcurrencyTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public FinancialCoreConcurrencyTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task DoubleSpendStressTest_20ConcurrentReserves_ShouldAllowExactlyThreeAndReconcileLedger()
    {
        var user = await RegisterUserAsync();
        await SeedExactBalanceAsync(user.User.AccountId, targetAvailable: 1_000m);

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 20).Select(async i =>
        {
            await startGate.Task;
            await using var scope = _factory.CreateAsyncScope();
            var accountService = scope.ServiceProvider.GetRequiredService<IAccountService>();
            return await accountService.ReserveFundsAtomicallyAsync(
                user.User.AccountId,
                300m,
                LedgerReferenceType.Order,
                Guid.CreateVersion7(),
                $"stress-reserve-{i}");
        }).ToArray();

        startGate.SetResult();
        var results = await Task.WhenAll(tasks);

        var succeeded = results.Count(r => r.IsSuccess);
        var rejected = results.Count(r => r.IsFailure && r.Error.Code == "account.insufficient_available_balance");

        succeeded.ShouldBe(3);
        rejected.ShouldBe(17);

        await using var verifyScope = _factory.CreateAsyncScope();
        var repo = verifyScope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var reconciliation = await repo.GetReconciliationReportAsync(user.User.AccountId);

        reconciliation.ShouldNotBeNull();
        reconciliation.AccountAvailable.ShouldBe(100m);
        reconciliation.AccountReserved.ShouldBe(99_900m);
        reconciliation.LedgerAvailableSum.ShouldBe(100m);
        reconciliation.LedgerReservedSum.ShouldBe(99_900m);
        reconciliation.IsBalanced.ShouldBeTrue();
    }

    [Fact]
    public async Task ConcurrentReserveAndRelease_ShouldPreserveTotalBalanceAndReconcile()
    {
        var user = await RegisterUserAsync();
        var accountId = user.User.AccountId;

        // Pre-reserve 5,000 so releases have reserved funds immediately available.
        await using (var setupScope = _factory.CreateAsyncScope())
        {
            var svc = setupScope.ServiceProvider.GetRequiredService<IAccountService>();
            var setup = await svc.ReserveFundsAtomicallyAsync(accountId, 5_000m, LedgerReferenceType.Order, Guid.CreateVersion7());
            setup.IsSuccess.ShouldBeTrue();
        }

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reserveTasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await startGate.Task;
            await using var scope = _factory.CreateAsyncScope();
            var svc = scope.ServiceProvider.GetRequiredService<IAccountService>();
            return await svc.ReserveFundsAtomicallyAsync(accountId, 200m, LedgerReferenceType.Order, Guid.CreateVersion7());
        });

        var releaseTasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await startGate.Task;
            await using var scope = _factory.CreateAsyncScope();
            var svc = scope.ServiceProvider.GetRequiredService<IAccountService>();
            return await svc.ReleaseFundsAtomicallyAsync(
                accountId,
                150m,
                LedgerEntryType.OrderCancelRelease,
                LedgerReferenceType.Order,
                Guid.CreateVersion7());
        });

        var allTasks = reserveTasks.Concat(releaseTasks).ToArray();
        startGate.SetResult();
        var results = await Task.WhenAll(allTasks);

        results.All(r => r.IsSuccess).ShouldBeTrue();

        await using var verifyScope = _factory.CreateAsyncScope();
        var repo = verifyScope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var reconciliation = await repo.GetReconciliationReportAsync(accountId);

        reconciliation.ShouldNotBeNull();
        reconciliation.AccountAvailable.ShouldBe(94_500m);
        reconciliation.AccountReserved.ShouldBe(5_500m);
        (reconciliation.AccountAvailable + reconciliation.AccountReserved).ShouldBe(100_000m);
        reconciliation.IsBalanced.ShouldBeTrue();
    }

    [Fact]
    public async Task IdempotencyStore_10ConcurrentIdenticalRequests_ShouldAcquireOnceReplayMismatchAndReclaim()
    {
        var user = await RegisterUserAsync();
        var accountId = user.User.AccountId;
        var key = $"order-idem-{Guid.NewGuid():N}";
        const string canonicalBody = """{"symbol":"BTC-USD","side":"Buy","quantity":0.5}""";

        string requestHash;
        await using (var hashScope = _factory.CreateAsyncScope())
        {
            requestHash = hashScope.ServiceProvider.GetRequiredService<IIdempotencyStore>().ComputeRequestHash(canonicalBody);
        }

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await startGate.Task;
            await using var scope = _factory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
            return await store.TryAcquireAsync(accountId, key, requestHash, TimeSpan.FromHours(24));
        }).ToArray();

        startGate.SetResult();
        var results = await Task.WhenAll(tasks);

        results.Count(r => r.Status == IdempotencyAcquireStatus.Acquired).ShouldBe(1);
        results.Count(r => r.Status == IdempotencyAcquireStatus.InProgress).ShouldBe(9);

        var winner = results.Single(r => r.Status == IdempotencyAcquireStatus.Acquired);
        winner.RecordId.ShouldNotBeNull();

        // Complete the winning record atomically inside a transaction
        const string responseJson = """{"orderId":"01940000-0000-7000-8000-000000000099","status":"Open"}""";
        await using (var completeScope = _factory.CreateAsyncScope())
        {
            var txRunner = completeScope.ServiceProvider.GetRequiredService<ITransactionRunner>();
            var store = completeScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
            await txRunner.ExecuteInTransactionAsync(async ct =>
            {
                await store.MarkCompletedAsync(winner.RecordId!.Value, StatusCodes.Status201Created, responseJson, ct);
                return PerpArena.Domain.Common.Result.Success();
            });
        }

        // Subsequent identical request -> Replayed with exact status & body
        await using (var replayScope = _factory.CreateAsyncScope())
        {
            var store = replayScope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
            var replay = await store.TryAcquireAsync(accountId, key, requestHash, TimeSpan.FromHours(24));
            replay.Status.ShouldBe(IdempotencyAcquireStatus.Replayed);
            replay.CachedStatusCode.ShouldBe(StatusCodes.Status201Created);
            replay.CachedResponseBody.ShouldNotBeNull();
            replay.CachedResponseBody.ShouldContain("01940000-0000-7000-8000-000000000099");

            // Same key with different payload -> PayloadMismatch
            var differentHash = store.ComputeRequestHash("""{"symbol":"ETH-USD","side":"Buy","quantity":2}""");
            var mismatch = await store.TryAcquireAsync(accountId, key, differentHash, TimeSpan.FromHours(24));
            mismatch.Status.ShouldBe(IdempotencyAcquireStatus.PayloadMismatch);

            // Failed claim can be reclaimed
            var retryKey = $"reclaim-{Guid.NewGuid():N}";
            var firstClaim = await store.TryAcquireAsync(accountId, retryKey, requestHash, TimeSpan.FromHours(24));
            firstClaim.Status.ShouldBe(IdempotencyAcquireStatus.Acquired);

            await store.MarkFailedAsync(firstClaim.RecordId!.Value);

            var reclaim = await store.TryAcquireAsync(accountId, retryKey, requestHash, TimeSpan.FromHours(24));
            reclaim.Status.ShouldBe(IdempotencyAcquireStatus.Acquired);
            reclaim.RecordId.ShouldBe(firstClaim.RecordId);
        }
    }

    [Fact]
    public async Task AccountEndpoints_ShouldReturnSummaryAndKeysetPaginatedLedgerOnlyForAuthenticatedUser()
    {
        var userA = await RegisterUserAsync();
        var userB = await RegisterUserAsync();

        // Create 3 additional ledger movements for User A (total 4 including InitialDeposit)
        await using (var scope = _factory.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var refId = Guid.CreateVersion7();
            (await svc.ReserveFundsAtomicallyAsync(userA.User.AccountId, 1_000m, LedgerReferenceType.Order, refId)).IsSuccess.ShouldBeTrue();
            (await svc.ReleaseFundsAtomicallyAsync(userA.User.AccountId, 400m, LedgerEntryType.OrderCancelRelease, LedgerReferenceType.Order, refId)).IsSuccess.ShouldBeTrue();
            (await svc.ReserveFundsAtomicallyAsync(userA.User.AccountId, 200m, LedgerReferenceType.Order, Guid.CreateVersion7())).IsSuccess.ShouldBeTrue();
        }

        // Verify unauthenticated access returns 401
        (await _client.GetAsync("/api/v1/accounts/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // User A account summary
        using var summaryReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/accounts/me");
        summaryReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userA.AccessToken);
        var summaryRes = await _client.SendAsync(summaryReq);
        summaryRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var summary = (await summaryRes.Content.ReadFromJsonAsync<AccountSummaryResponse>())!;
        summary.AccountId.ShouldBe(userA.User.AccountId);
        summary.AvailableBalance.ShouldBe(99_200m);
        summary.ReservedBalance.ShouldBe(800m);
        summary.TotalBalance.ShouldBe(100_000m);

        // Keyset page 1 (pageSize=2)
        var page1 = await GetLedgerPageAsync(userA.AccessToken, "/api/v1/accounts/me/ledger?pageSize=2");
        page1.Items.Count.ShouldBe(2);
        page1.HasMore.ShouldBeTrue();
        page1.NextBeforeSequence.ShouldNotBeNull();
        page1.Items[0].SequenceNumber.ShouldBeGreaterThan(page1.Items[1].SequenceNumber);

        // Keyset page 2
        var page2 = await GetLedgerPageAsync(
            userA.AccessToken,
            $"/api/v1/accounts/me/ledger?pageSize=2&beforeSequence={page1.NextBeforeSequence}");
        page2.Items.Count.ShouldBe(2);
        page2.HasMore.ShouldBeFalse();
        page2.NextBeforeSequence.ShouldBeNull();
        page2.Items[0].SequenceNumber.ShouldBeLessThan(page1.Items[^1].SequenceNumber);
        page2.Items[^1].EntryType.ShouldBe(nameof(LedgerEntryType.InitialDeposit));

        // User B only sees their own 1 InitialDeposit entry
        var userBPage = await GetLedgerPageAsync(userB.AccessToken, "/api/v1/accounts/me/ledger?pageSize=10");
        userBPage.Items.Count.ShouldBe(1);
        userBPage.Items[0].EntryType.ShouldBe(nameof(LedgerEntryType.InitialDeposit));
    }

    private async Task<LedgerPageResponse> GetLedgerPageAsync(string accessToken, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var res = await _client.SendAsync(req);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<LedgerPageResponse>())!;
    }

    private async Task<AuthResponse> RegisterUserAsync()
    {
        var email = $"core-{Guid.NewGuid():N}@perparena.test";
        var res = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "StrongPass1"));
        res.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private async Task SeedExactBalanceAsync(Guid accountId, decimal targetAvailable)
    {
        await using var scope = _factory.CreateAsyncScope();
        var txRunner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        var locker = scope.ServiceProvider.GetRequiredService<IRowLocker>();
        var repo = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();

        await txRunner.ExecuteInTransactionAsync(async ct =>
        {
            var account = (await locker.LockAccountAsync(accountId, ct))!;
            var deltaToReserve = account.AvailableBalance - targetAvailable;
            if (deltaToReserve > 0m)
            {
                account.ReserveFunds(deltaToReserve, clock.UtcNow).IsSuccess.ShouldBeTrue();
                repo.AddLedgerEntry(LedgerEntry.Create(
                    accountId,
                    LedgerEntryType.Adjustment,
                    -deltaToReserve,
                    deltaToReserve,
                    0m,
                    account.AvailableBalance,
                    account.ReservedBalance,
                    account.PositionMargin,
                    LedgerReferenceType.System,
                    accountId,
                    clock.UtcNow,
                    "Test balance normalization.").Value);
                await uow.SaveChangesAsync(ct);
            }

            return PerpArena.Domain.Common.Result.Success();
        });
    }
}
