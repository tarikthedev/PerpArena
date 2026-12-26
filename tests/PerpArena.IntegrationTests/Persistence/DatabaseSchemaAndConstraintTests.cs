using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shouldly;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Identity;
using PerpArena.Domain.Portfolio;
using PerpArena.Infrastructure.Persistence;
using PerpArena.Infrastructure.Persistence.Entities;
using PerpArena.Infrastructure.Persistence.Seeding;
using PerpArena.IntegrationTests.Infrastructure;
using Xunit;

namespace PerpArena.IntegrationTests.Persistence;

public sealed class DatabaseSchemaAndConstraintTests : IClassFixture<ApiWebApplicationFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly ApiWebApplicationFactory _factory;

    public DatabaseSchemaAndConstraintTests(ApiWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MigrationAndSeeding_ShouldCreate20FuturesInstrumentsAndBeIdempotent()
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();

        var symbolsBefore = await db.Instruments.Select(i => i.Symbol).OrderBy(s => s).ToListAsync();
        symbolsBefore.Count.ShouldBe(20);
        symbolsBefore.ShouldContain("BTCUSDT");
        symbolsBefore.ShouldContain("ETHUSDT");
        symbolsBefore.ShouldContain("SOLUSDT");
        symbolsBefore.ShouldNotContain("AAPL");

        await initializer.SeedInstrumentsAsync();
        (await db.Instruments.CountAsync()).ShouldBe(20);
    }

    [Fact]
    public async Task CheckConstraints_ShouldRejectInvalidFuturesData()
    {
        var (accountId, instrumentId) = await CreateAccountAndGetInstrumentAsync();

        await AssertCheckViolationAsync("UPDATE trading_accounts SET available_balance = -0.01 WHERE id = {0}", accountId);
        await AssertCheckViolationAsync("UPDATE trading_accounts SET reserved_balance = -0.01 WHERE id = {0}", accountId);
        await AssertCheckViolationAsync("UPDATE trading_accounts SET position_margin = -0.01 WHERE id = {0}", accountId);
        await AssertCheckViolationAsync("UPDATE trading_accounts SET default_leverage = 25 WHERE id = {0}", accountId);

        // Open position with zero initial margin violates ck_positions_margin_matches_open_state
        await AssertCheckViolationAsync(
            """
            INSERT INTO positions (id, account_id, instrument_id, net_quantity, leverage, initial_margin, average_entry_price, cumulative_realized_pnl, created_at, updated_at)
            VALUES ({0}, {1}, {2}, 1.0, 5, 0.0, 50000.0, 0.0, {3}, {3})
            """,
            Guid.CreateVersion7(), accountId, instrumentId, Now);

        // Order with leverage > 20 violates ck_orders_leverage_bounds
        await AssertCheckViolationAsync(
            """
            INSERT INTO orders (id, account_id, instrument_id, side, order_type, status, quantity, filled_quantity, initial_reserved_amount, remaining_reserved_amount, leverage, reduce_only, is_liquidation, idempotency_key, created_at, updated_at)
            VALUES ({0}, {1}, {2}, 1, 1, 2, 1.0, 0.0, 0.0, 0.0, 25, false, false, {3}, {4}, {4})
            """,
            Guid.CreateVersion7(), accountId, instrumentId, $"chk-{Guid.NewGuid():N}", Now);

        // Limit order without limit_price
        await AssertCheckViolationAsync(
            """
            INSERT INTO orders (id, account_id, instrument_id, side, order_type, status, quantity, filled_quantity, limit_price, initial_reserved_amount, remaining_reserved_amount, leverage, reduce_only, is_liquidation, idempotency_key, created_at, updated_at)
            VALUES ({0}, {1}, {2}, 1, 2, 2, 1.0, 0.0, NULL, 100.0, 100.0, 5, false, false, {3}, {4}, {4})
            """,
            Guid.CreateVersion7(), accountId, instrumentId, $"chk-{Guid.NewGuid():N}", Now);
    }

    [Fact]
    public async Task UniqueConstraints_ShouldRejectDuplicates()
    {
        var email = $"dup-{Guid.NewGuid():N}@perparena.test";
        var (accountId, instrumentId) = await CreateAccountAndGetInstrumentAsync(email);

        await AssertUniqueViolationAsync(async db =>
        {
            db.Users.Add(User.Create(email, "hash-2", Now).Value);
            await db.SaveChangesAsync();
        });

        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            db.Positions.Add(Position.Create(accountId, instrumentId, Now).Value);
            await db.SaveChangesAsync();
        }

        await AssertUniqueViolationAsync(async db =>
        {
            db.Positions.Add(Position.Create(accountId, instrumentId, Now).Value);
            await db.SaveChangesAsync();
        });

        var idempotencyKey = $"idem-{Guid.NewGuid():N}";
        var requestHash = new string('a', 64);
        await using (var scope = _factory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                AccountId = accountId,
                IdempotencyKey = idempotencyKey,
                RequestHash = requestHash,
                Status = IdempotencyStatus.InProgress,
                CreatedAt = Now,
                ExpiresAt = Now.AddHours(24)
            });
            await db.SaveChangesAsync();
        }

        await AssertUniqueViolationAsync(async db =>
        {
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                AccountId = accountId,
                IdempotencyKey = idempotencyKey,
                RequestHash = requestHash,
                Status = IdempotencyStatus.InProgress,
                CreatedAt = Now,
                ExpiresAt = Now.AddHours(24)
            });
            await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task OptimisticConcurrency_Xmin_ShouldThrowOnConcurrentAccountUpdate()
    {
        var (accountId, _) = await CreateAccountAndGetInstrumentAsync();

        await using var scope1 = _factory.CreateAsyncScope();
        await using var scope2 = _factory.CreateAsyncScope();
        var db1 = scope1.ServiceProvider.GetRequiredService<PerpArenaDbContext>();
        var db2 = scope2.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var account1 = await db1.TradingAccounts.SingleAsync(a => a.Id == accountId);
        var account2 = await db2.TradingAccounts.SingleAsync(a => a.Id == accountId);

        account1.ReserveFunds(100m, Now.AddSeconds(1)).IsSuccess.ShouldBeTrue();
        await db1.SaveChangesAsync();

        account2.ReserveFunds(200m, Now.AddSeconds(2)).IsSuccess.ShouldBeTrue();
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task PartialIndexes_ShouldExistInPostgresCatalog()
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var indexes = await db.Database
            .SqlQueryRaw<PgIndexRow>(
                """
                SELECT indexname AS "IndexName", indexdef AS "IndexDef"
                FROM pg_indexes
                WHERE schemaname = 'public'
                  AND indexname IN (
                    'ix_orders_active_matching',
                    'ix_orders_pending_stop',
                    'ix_outbox_messages_unprocessed',
                    'ix_positions_open_instrument'
                  )
                """)
            .ToListAsync();

        indexes.Count.ShouldBe(4);
    }

    private async Task<(Guid AccountId, Guid InstrumentId)> CreateAccountAndGetInstrumentAsync(string? email = null)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var user = User.Create(email ?? $"user-{Guid.NewGuid():N}@perparena.test", "argon2-test-hash", Now).Value;
        var account = TradingAccount.Create(user.Id, "USD", 10_000m, Now).Value;
        var instrument = await db.Instruments.FirstAsync();

        db.Users.Add(user);
        db.TradingAccounts.Add(account);
        await db.SaveChangesAsync();

        return (account.Id, instrument.Id);
    }

    private async Task AssertCheckViolationAsync(string sql, params object[] parameters)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var ex = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql, parameters));
        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    private async Task AssertUniqueViolationAsync(Func<PerpArenaDbContext, Task> action)
    {
        await using var scope = _factory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PerpArenaDbContext>();

        var ex = await Should.ThrowAsync<DbUpdateException>(() => action(db));
        var pgEx = ex.InnerException.ShouldBeOfType<PostgresException>();
        pgEx.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    private sealed class PgIndexRow
    {
        public string IndexName { get; set; } = string.Empty;
        public string IndexDef { get; set; } = string.Empty;
    }
}
