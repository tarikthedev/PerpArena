using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PerpArena.Application.Modules.Auth;
using PerpArena.Domain.Accounts;
using PerpArena.Infrastructure.Persistence;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Auth;

public sealed class AuthEndpointTests : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public AuthEndpointTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Register_ShouldAtomicallyCreateUserAccountAndInitialDepositLedger()
    {
        var email = $"trader-{Guid.NewGuid():N}@perparena.test";
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest(email.ToUpperInvariant(), "StrongPass1"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth.ShouldNotBeNull();
        auth.AccessToken.ShouldNotBeNullOrWhiteSpace();
        auth.RefreshToken.ShouldNotBeNullOrWhiteSpace();
        auth.User.Email.ShouldBe(email);
        auth.User.Currency.ShouldBe("USD");
        auth.User.AvailableBalance.ShouldBe(100_000m);
        auth.User.ReservedBalance.ShouldBe(0m);

        // Verify persisted User + TradingAccount + InitialDeposit LedgerEntry
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == auth.User.UserId);
        user.ShouldNotBeNull();
        user.PasswordHash.ShouldStartWith("$argon2id$");

        var account = await db.TradingAccounts.SingleOrDefaultAsync(a => a.Id == auth.User.AccountId);
        account.ShouldNotBeNull();
        account.AvailableBalance.ShouldBe(100_000m);
        account.ReservedBalance.ShouldBe(0m);

        var ledgerEntries = await db.LedgerEntries.Where(e => e.AccountId == account.Id).ToListAsync();
        ledgerEntries.Count.ShouldBe(1);
        ledgerEntries[0].EntryType.ShouldBe(LedgerEntryType.InitialDeposit);
        ledgerEntries[0].AvailableDelta.ShouldBe(100_000m);
        ledgerEntries[0].ReservedDelta.ShouldBe(0m);
        ledgerEntries[0].AvailableBalanceAfter.ShouldBe(100_000m);
        ledgerEntries[0].ReservedBalanceAfter.ShouldBe(0m);
        ledgerEntries[0].ReferenceType.ShouldBe(LedgerReferenceType.AccountProvisioning);
        ledgerEntries[0].ReferenceId.ShouldBe(account.Id);

        // Verify JWT authenticates GET /api/v1/auth/me
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var meResponse = await _client.SendAsync(meRequest);

        meResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = await meResponse.Content.ReadFromJsonAsync<CurrentUserProfileResponse>();
        profile.ShouldNotBeNull();
        profile.UserId.ShouldBe(auth.User.UserId);
        profile.AccountId.ShouldBe(auth.User.AccountId);
        profile.TotalBalance.ShouldBe(100_000m);
    }

    [Fact]
    public async Task Register_ShouldRejectDuplicateEmailCaseInsensitivelyWith409Conflict()
    {
        var email = $"dup-{Guid.NewGuid():N}@perparena.test";
        var first = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "StrongPass1"));
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        var second = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest(email.ToUpperInvariant(), "StrongPass2"));
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Login_ShouldSucceedWithValidCredentialsAndLockoutAfterFiveFailedAttempts()
    {
        var email = $"lock-{Guid.NewGuid():N}@perparena.test";
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "StrongPass1"));
        reg.StatusCode.ShouldBe(HttpStatusCode.Created);

        var validLogin = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "StrongPass1"));
        validLogin.StatusCode.ShouldBe(HttpStatusCode.OK);

        for (var i = 0; i < 5; i++)
        {
            var failed = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "WrongPass1"));
            failed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // Even the correct password must now fail while account is locked
        var locked = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "StrongPass1"));
        locked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var doc = JsonDocument.Parse(await locked.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().ShouldBe("auth.account_locked");
    }

    [Fact]
    public async Task Refresh_ShouldRotateTokenAndRevokeEntireFamilyWhenReused()
    {
        var email = $"rotate-{Guid.NewGuid():N}@perparena.test";
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "StrongPass1"));
        var initial = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var token1 = initial.RefreshToken;

        // Rotate R1 -> R2
        var refresh1 = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(token1));
        refresh1.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotated = (await refresh1.Content.ReadFromJsonAsync<AuthResponse>())!;
        var token2 = rotated.RefreshToken;
        token2.ShouldNotBe(token1);

        // Reuse revoked R1 -> must detect reuse and revoke entire session family
        var reuse = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(token1));
        reuse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using (var doc = JsonDocument.Parse(await reuse.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("code").GetString().ShouldBe("auth.refresh_token_reused");
        }

        // R2 must now also be revoked!
        var refresh2 = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(token2));
        refresh2.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoints_ShouldEnforceJwtAuthAndPreventCrossUserIdor()
    {
        // Unauthenticated GET /me -> 401
        var unauth = await _client.GetAsync("/api/v1/auth/me");
        unauth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var regA = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"usera-{Guid.NewGuid():N}@perparena.test", "StrongPass1"));
        var userA = (await regA.Content.ReadFromJsonAsync<AuthResponse>())!;

        var regB = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest($"userb-{Guid.NewGuid():N}@perparena.test", "StrongPass1"));
        var userB = (await regB.Content.ReadFromJsonAsync<AuthResponse>())!;

        // User B attempts to revoke User A's refresh token -> 403 Forbidden
        using var idorLogout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new LogoutRequest(userA.RefreshToken))
        };
        idorLogout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userB.AccessToken);
        var idorResponse = await _client.SendAsync(idorLogout);
        idorResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // User A's token must still be valid
        var refreshA = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(userA.RefreshToken));
        refreshA.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotatedA = (await refreshA.Content.ReadFromJsonAsync<AuthResponse>())!;

        // User A logs out own token -> 204 No Content and subsequent refresh fails
        using var logoutA = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new LogoutRequest(rotatedA.RefreshToken))
        };
        logoutA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotatedA.AccessToken);
        var logoutAResponse = await _client.SendAsync(logoutA);
        logoutAResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var afterLogout = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(rotatedA.RefreshToken));
        afterLogout.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
