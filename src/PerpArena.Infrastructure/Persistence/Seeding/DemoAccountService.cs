using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Events;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Options;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.Identity;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using PerpArena.Domain.Services;
using PerpArena.Domain.Social;

namespace PerpArena.Infrastructure.Persistence.Seeding;

public sealed class DemoAccountService : IDemoAccountService
{
    private const int MaxActiveSandboxes = 40;
    private static readonly TimeSpan SandboxMaxAge = TimeSpan.FromHours(2);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromMinutes(10);

    private static readonly SemaphoreSlim NpcSeedLock = new(1, 1);
    private static readonly SemaphoreSlim CleanupLock = new(1, 1);
    private static volatile bool _npcsVerified;
    private static DateTimeOffset _lastPurgeUtc = DateTimeOffset.MinValue;
    private static string? _cachedLockedPasswordHash;

    private readonly PerpArenaDbContext _dbContext;
    private readonly IAuthRepository _authRepository;
    private readonly ITokenService _tokenService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IFeeCalculator _feeCalculator;
    private readonly IOrderMatchingNotifier _matchingNotifier;
    private readonly IDemoActivityTracker _demoActivityTracker;
    private readonly IClock _clock;
    private readonly TradingOptions _tradingOptions;
    private readonly ILogger<DemoAccountService> _logger;

    public DemoAccountService(
        PerpArenaDbContext dbContext,
        IAuthRepository authRepository,
        ITokenService tokenService,
        IPasswordHasher passwordHasher,
        IMarketDataProvider marketDataProvider,
        IFeeCalculator feeCalculator,
        IOrderMatchingNotifier matchingNotifier,
        IDemoActivityTracker demoActivityTracker,
        IClock clock,
        IOptions<TradingOptions> tradingOptions,
        ILogger<DemoAccountService> logger)
    {
        _dbContext = dbContext;
        _authRepository = authRepository;
        _tokenService = tokenService;
        _passwordHasher = passwordHasher;
        _marketDataProvider = marketDataProvider;
        _feeCalculator = feeCalculator;
        _matchingNotifier = matchingNotifier;
        _demoActivityTracker = demoActivityTracker;
        _clock = clock;
        _tradingOptions = tradingOptions.Value;
        _logger = logger;
    }

    public async Task<Result<AuthResponse>> LoginDemoAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        await EnsureNpcFriendsSeededAsync(now, cancellationToken);
        await PurgeExpiredSandboxesIfDueAsync(now, cancellationToken);

        var instruments = await _dbContext.Instruments
            .AsNoTracking()
            .Where(i => i.IsActive)
            .ToDictionaryAsync(i => i.Symbol, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var btc = instruments.GetValueOrDefault("BTCUSDT") ?? instruments.Values.First();
        var eth = instruments.GetValueOrDefault("ETHUSDT") ?? btc;
        var sol = instruments.GetValueOrDefault("SOLUSDT") ?? btc;
        var bnb = instruments.GetValueOrDefault("BNBUSDT") ?? eth;
        var hype = instruments.GetValueOrDefault("HYPEUSDT") ?? sol;

        var sandboxUserId = Guid.CreateVersion7();
        var sandboxAccountId = Guid.CreateVersion7();
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var sandboxEmail = $"demo-{shortId}{DemoAccountConstants.SandboxEmailSuffix}";

        var lockedPasswordHash = GetOrCreateLockedPasswordHash();
        var initialBalance = _tradingOptions.InitialVirtualBalance;
        var startTs = now.AddDays(-14);

        var generatedRefresh = _tokenService.GenerateRefreshToken();
        User demoUser;
        TradingAccount demoAccount;

        await using (var tx = await _dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            (demoUser, demoAccount) = CreateUserAccount(
                sandboxUserId,
                sandboxAccountId,
                sandboxEmail,
                lockedPasswordHash,
                initialBalance,
                startTs,
                updatedAt: now);

            var positionsMap = new Dictionary<(Guid AccountId, Guid InstrumentId), Position>();

            // 18 realistic closed round-trips (~+12% realized, Consistent Trader, Top Trade ~11%)
            var demoTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (btc,  OrderSide.Buy,  0.40m, 64_200m, 66_450m, 5, 310),
                (eth,  OrderSide.Sell, 12m,   2_180m,  2_090m,  5, 290),
                (sol,  OrderSide.Buy,  250m,  82.00m,  86.80m,  5, 272),
                (bnb,  OrderSide.Buy,  40m,   585.00m, 574.00m, 5, 250),
                (btc,  OrderSide.Sell, 0.35m, 67_100m, 65_100m, 5, 232),
                (hype, OrderSide.Buy,  300m,  62.000m, 66.200m, 5, 214),
                (eth,  OrderSide.Buy,  10m,   2_010m,  2_120m,  5, 196),
                (sol,  OrderSide.Sell, 220m,  89.50m,  92.80m,  5, 178),
                (btc,  OrderSide.Buy,  0.50m, 65_000m, 67_800m, 5, 160),
                (bnb,  OrderSide.Sell, 35m,   605.00m, 581.00m, 5, 142),
                (hype, OrderSide.Sell, 250m,  68.500m, 65.200m, 5, 124),
                (eth,  OrderSide.Buy,  15m,   2_060m,  2_015m,  5, 108),
                (sol,  OrderSide.Buy,  280m,  80.50m,  85.90m,  5, 92),
                (btc,  OrderSide.Sell, 0.30m, 68_400m, 69_600m, 5, 76),
                (hype, OrderSide.Buy,  350m,  63.400m, 68.100m, 5, 60),
                (eth,  OrderSide.Sell, 14m,   2_150m,  2_055m,  5, 44),
                (bnb,  OrderSide.Buy,  30m,   590.00m, 577.00m, 5, 28),
                (btc,  OrderSide.Buy,  0.45m, 66_200m, 68_900m, 5, 14)
            };
            SeedClosedRoundTrips(demoAccount, demoTrades, positionsMap, now);

            // 2 live open positions with OCO TP/SL anchored to live Binance prices.
            var btcLive = GetLiveReferencePrice(btc, 68_000m);
            var btcEntry = QuantizePrice(btcLive * 0.988m, btc.TickSize);
            var btcTp = QuantizePrice(btcEntry * 1.045m, btc.TickSize);
            var btcSl = QuantizePrice(btcEntry * 0.975m, btc.TickSize);
            var btcQty = QuantizeQty(0.15m, btc.LotSize, btc.MinQuantity);
            OpenPositionWithTpSl(demoAccount, btc, OrderSide.Buy, btcQty, btcEntry, leverage: 5, btcTp, btcSl, positionsMap, now.AddHours(-6));

            var ethLive = GetLiveReferencePrice(eth, 2_050m);
            var ethEntry = QuantizePrice(ethLive * 1.009m, eth.TickSize);
            var ethTp = QuantizePrice(ethEntry * 0.960m, eth.TickSize);
            var ethSl = QuantizePrice(ethEntry * 1.025m, eth.TickSize);
            var ethQty = QuantizeQty(2.5m, eth.LotSize, eth.MinQuantity);
            OpenPositionWithTpSl(demoAccount, eth, OrderSide.Sell, ethQty, ethEntry, leverage: 5, ethTp, ethSl, positionsMap, now.AddHours(-3));

            // 4 accepted friendships with read-only NPC friends + 1 pending incoming request from Elena.
            AddAcceptedFriendship(sandboxUserId, DemoAccountConstants.AlexUserId, now.AddDays(-12));
            AddAcceptedFriendship(sandboxUserId, DemoAccountConstants.DaveUserId, now.AddDays(-11));
            AddAcceptedFriendship(sandboxUserId, DemoAccountConstants.MayaUserId, now.AddDays(-10));
            AddAcceptedFriendship(sandboxUserId, DemoAccountConstants.KyleUserId, now.AddDays(-9));
            var pendingReq = Friendship.Create(DemoAccountConstants.ElenaUserId, sandboxUserId, now.AddHours(-4)).Value;
            _dbContext.Friendships.Add(pendingReq);

            var refreshResult = RefreshToken.Create(
                demoUser.Id,
                generatedRefresh.TokenHash,
                Guid.CreateVersion7(),
                generatedRefresh.ExpiresAt,
                now);
            if (refreshResult.IsFailure)
            {
                return refreshResult.Error;
            }

            _authRepository.AddRefreshToken(refreshResult.Value);

            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        // Track active demo account and wake matching engine for its open positions.
        _demoActivityTracker.MarkDemoAccountActive(sandboxAccountId);
        await _matchingNotifier.NotifyOrderPlacedAsync(btc.Id, cancellationToken);
        if (eth.Id != btc.Id)
        {
            await _matchingNotifier.NotifyOrderPlacedAsync(eth.Id, cancellationToken);
        }

        _logger.LogInformation("Provisioned isolated ephemeral demo sandbox {Email} (AccountId={AccountId}).", sandboxEmail, sandboxAccountId);

        var accessToken = _tokenService.GenerateAccessToken(
            demoUser.Id,
            demoAccount.Id,
            demoUser.Email,
            demoUser.SecurityStamp);

        var userDto = new AuthUserDto(
            demoUser.Id,
            demoAccount.Id,
            demoUser.Email,
            demoAccount.Currency,
            demoAccount.AvailableBalance,
            demoAccount.ReservedBalance,
            demoAccount.PositionMargin,
            demoAccount.DefaultLeverage);

        return Result.Success(new AuthResponse(
            accessToken.Token,
            accessToken.ExpiresAt,
            generatedRefresh.RawToken,
            generatedRefresh.ExpiresAt,
            userDto));
    }

    public async Task CleanupDemoSessionAsync(Guid userId, Guid accountId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || accountId == Guid.Empty)
        {
            return;
        }

        var email = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .SingleOrDefaultAsync(cancellationToken);

        // Defense in depth: strictly refuse to touch real users or static NPC friends.
        if (email is null || !email.EndsWith(DemoAccountConstants.SandboxEmailSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await DeleteUserAccountsAsync([userId], [accountId], cancellationToken);
        _demoActivityTracker.UnregisterDemoAccount(accountId);

        _logger.LogInformation("Cleaned up ephemeral demo sandbox {Email} on logout.", email);
    }

    private async Task EnsureNpcFriendsSeededAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (_npcsVerified)
        {
            return;
        }

        await NpcSeedLock.WaitAsync(ct);
        try
        {
            if (_npcsVerified)
            {
                return;
            }

            var existingNpcCount = await _dbContext.Users
                .AsNoTracking()
                .CountAsync(u => DemoAccountConstants.NpcFriendUserIds.Contains(u.Id), ct);

            // One-time cleanup of the legacy shared demo@perparena.app account if it still exists.
            var legacyExists = await _dbContext.Users
                .AsNoTracking()
                .AnyAsync(u => u.Id == DemoAccountConstants.LegacyPrimaryDemoUserId, ct);

            if (legacyExists)
            {
                await DeleteUserAccountsAsync(
                    [DemoAccountConstants.LegacyPrimaryDemoUserId],
                    [DemoAccountConstants.LegacyPrimaryDemoAccountId],
                    ct);
            }

            if (existingNpcCount == DemoAccountConstants.NpcFriendUserIds.Length)
            {
                _npcsVerified = true;
                return;
            }

            var instruments = await _dbContext.Instruments
                .AsNoTracking()
                .Where(i => i.IsActive)
                .ToDictionaryAsync(i => i.Symbol, StringComparer.OrdinalIgnoreCase, ct);

            var btc = instruments.GetValueOrDefault("BTCUSDT") ?? instruments.Values.First();
            var eth = instruments.GetValueOrDefault("ETHUSDT") ?? btc;
            var sol = instruments.GetValueOrDefault("SOLUSDT") ?? btc;
            var bnb = instruments.GetValueOrDefault("BNBUSDT") ?? eth;
            var doge = instruments.GetValueOrDefault("DOGEUSDT") ?? sol;
            var hype = instruments.GetValueOrDefault("HYPEUSDT") ?? sol;

            // Remove any partial NPC rows cleanly before re-seeding the 5 showcase profiles.
            var npcAccountIds = DemoAccountConstants.NpcFriendAccountIds.ToArray();
            await DeleteUserAccountsAsync(DemoAccountConstants.NpcFriendUserIds, npcAccountIds, ct);

            var lockedPasswordHash = GetOrCreateLockedPasswordHash();
            var initialBalance = _tradingOptions.InitialVirtualBalance;
            var startTs = now.AddDays(-14);

            await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

            var alex = CreateUserAccount(DemoAccountConstants.AlexUserId, DemoAccountConstants.AlexAccountId, "alex.quant@perparena.app", lockedPasswordHash, initialBalance, startTs);
            var dave = CreateUserAccount(DemoAccountConstants.DaveUserId, DemoAccountConstants.DaveAccountId, "degen.dave@perparena.app", lockedPasswordHash, initialBalance, startTs);
            var maya = CreateUserAccount(DemoAccountConstants.MayaUserId, DemoAccountConstants.MayaAccountId, "maya.swing@perparena.app", lockedPasswordHash, initialBalance, startTs);
            var kyle = CreateUserAccount(DemoAccountConstants.KyleUserId, DemoAccountConstants.KyleAccountId, "kyle.yolo@perparena.app", lockedPasswordHash, initialBalance, startTs);
            var elena = CreateUserAccount(DemoAccountConstants.ElenaUserId, DemoAccountConstants.ElenaAccountId, "elena.macro@perparena.app", lockedPasswordHash, initialBalance, startTs);

            var positionsMap = new Dictionary<(Guid AccountId, Guid InstrumentId), Position>();

            // 1. alex.quant (Consistent Trader, ~+19% ROI, 16 closed trades)
            var alexTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (btc,  OrderSide.Buy,  0.50m, 64_000m, 66_800m, 5, 305),
                (eth,  OrderSide.Buy,  15m,   2_000m,  2_120m,  5, 282),
                (sol,  OrderSide.Sell, 300m,  88.00m,  83.50m,  5, 260),
                (bnb,  OrderSide.Buy,  45m,   580.00m, 565.00m, 5, 238),
                (btc,  OrderSide.Sell, 0.40m, 67_500m, 64_800m, 5, 215),
                (hype, OrderSide.Buy,  400m,  60.000m, 65.500m, 5, 194),
                (eth,  OrderSide.Sell, 12m,   2_160m,  2_040m,  5, 174),
                (sol,  OrderSide.Buy,  320m,  81.00m,  86.80m,  5, 156),
                (btc,  OrderSide.Buy,  0.45m, 65_200m, 64_100m, 5, 138),
                (bnb,  OrderSide.Sell, 40m,   610.00m, 578.00m, 5, 118),
                (eth,  OrderSide.Buy,  16m,   2_020m,  2_150m,  5, 96),
                (hype, OrderSide.Sell, 350m,  69.000m, 64.000m, 5, 78),
                (sol,  OrderSide.Buy,  280m,  82.50m,  80.20m,  5, 58),
                (btc,  OrderSide.Buy,  0.55m, 65_800m, 69_200m, 5, 38),
                (eth,  OrderSide.Sell, 15m,   2_180m,  2_060m,  5, 22),
                (bnb,  OrderSide.Buy,  50m,   582.00m, 616.00m, 5, 10)
            };
            SeedClosedRoundTrips(alex.Account, alexTrades, positionsMap, now);
            var solLive = GetLiveReferencePrice(sol, 85m);
            OpenPositionWithTpSl(alex.Account, sol, OrderSide.Buy, QuantizeQty(25m, sol.LotSize, sol.MinQuantity), QuantizePrice(solLive * 0.992m, sol.TickSize), 2, null, null, positionsMap, now.AddHours(-5));

            // 2. degen.dave (Single-Trade Spike! >85% of gross profit from one lucky hit)
            var daveTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (doge, OrderSide.Buy,  40_000m, 0.10000m, 0.08800m, 10, 260),
                (sol,  OrderSide.Sell, 100m,    85.00m,   80.00m,   10, 210),
                (eth,  OrderSide.Buy,  10m,     2_050m,   1_960m,   10, 160),
                (btc,  OrderSide.Buy,  0.50m,   65_000m,  65_900m,  10, 110),
                (btc,  OrderSide.Buy,  2.20m,   60_000m,  70_400m,  15, 50),
                (bnb,  OrderSide.Sell, 30m,     600.00m,  585.00m,  10, 18)
            };
            SeedClosedRoundTrips(dave.Account, daveTrades, positionsMap, now);

            // 3. maya.swing (Disciplined Grinder, ~+6.4% ROI, Flat)
            var mayaTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (btc,  OrderSide.Buy,  0.25m, 65_000m, 68_200m, 3, 280),
                (eth,  OrderSide.Sell, 8m,    2_150m,  2_030m,  3, 240),
                (sol,  OrderSide.Buy,  150m,  81.00m,  78.50m,  3, 200),
                (bnb,  OrderSide.Buy,  25m,   580.00m, 618.00m, 3, 164),
                (btc,  OrderSide.Sell, 0.25m, 68_000m, 65_100m, 3, 132),
                (hype, OrderSide.Buy,  150m,  63.000m, 69.500m, 3, 98),
                (eth,  OrderSide.Buy,  10m,   2_040m,  2_005m,  3, 72),
                (sol,  OrderSide.Sell, 180m,  88.00m,  82.20m,  3, 48),
                (bnb,  OrderSide.Buy,  20m,   588.00m, 622.00m, 3, 26),
                (btc,  OrderSide.Buy,  0.20m, 66_000m, 71_500m, 3, 12)
            };
            SeedClosedRoundTrips(maya.Account, mayaTrades, positionsMap, now);

            // 4. kyle.yolo (High-Risk Gambler, ~-16.5% ROI, >25% max drawdown)
            var kyleTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (btc,  OrderSide.Buy,  1.20m, 69_000m, 64_200m, 15, 290),
                (eth,  OrderSide.Buy,  40m,   2_200m,  1_990m,  15, 240),
                (sol,  OrderSide.Sell, 500m,  80.00m,  92.50m,  15, 195),
                (hype, OrderSide.Buy,  450m,  72.000m, 63.000m, 15, 150),
                (btc,  OrderSide.Sell, 0.80m, 63_500m, 66_800m, 15, 110),
                (eth,  OrderSide.Buy,  25m,   2_000m,  2_190m,  10, 75),
                (sol,  OrderSide.Buy,  300m,  82.00m,  90.50m,  10, 42),
                (bnb,  OrderSide.Buy,  80m,   590.00m, 635.00m, 10, 16)
            };
            SeedClosedRoundTrips(kyle.Account, kyleTrades, positionsMap, now);
            var dogeLive = GetLiveReferencePrice(doge, 0.10m);
            OpenPositionWithTpSl(kyle.Account, doge, OrderSide.Sell, QuantizeQty(5000m, doge.LotSize, doge.MinQuantity), QuantizePrice(dogeLive * 1.01m, doge.TickSize), 2, null, null, positionsMap, now.AddHours(-2));

            // 5. elena.macro (Pending incoming friend showcase)
            var elenaTrades = new (Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)[]
            {
                (btc, OrderSide.Buy,  0.30m, 64_500m, 66_900m, 4, 200),
                (eth, OrderSide.Sell, 10m,   2_140m,  2_070m,  4, 150),
                (sol, OrderSide.Buy,  200m,  82.00m,  85.10m,  4, 100),
                (bnb, OrderSide.Buy,  25m,   595.00m, 588.00m, 4, 60),
                (btc, OrderSide.Buy,  0.25m, 66_000m, 68_400m, 4, 20)
            };
            SeedClosedRoundTrips(elena.Account, elenaTrades, positionsMap, now);

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            _npcsVerified = true;
            _logger.LogInformation("Seeded 5 read-only PerpArena demo showcase friend profiles.");
        }
        finally
        {
            NpcSeedLock.Release();
        }
    }

    private async Task PurgeExpiredSandboxesIfDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (now - _lastPurgeUtc < PurgeInterval)
        {
            return;
        }

        if (!await CleanupLock.WaitAsync(0, ct))
        {
            return;
        }

        try
        {
            if (now - _lastPurgeUtc < PurgeInterval)
            {
                return;
            }

            _lastPurgeUtc = now;
            var cutoff = now - SandboxMaxAge;

            var sandboxes = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.Email.EndsWith(DemoAccountConstants.SandboxEmailSuffix))
                .Join(
                    _dbContext.TradingAccounts.AsNoTracking(),
                    u => u.Id,
                    a => a.UserId,
                    (u, a) => new { UserId = u.Id, AccountId = a.Id, u.CreatedAt })
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync(ct);

            var toDelete = sandboxes
                .Where((x, idx) => x.CreatedAt < cutoff || idx >= MaxActiveSandboxes)
                .ToList();

            if (toDelete.Count == 0)
            {
                return;
            }

            var userIds = toDelete.Select(x => x.UserId).ToArray();
            var accountIds = toDelete.Select(x => x.AccountId).ToArray();

            await DeleteUserAccountsAsync(userIds, accountIds, ct);
            foreach (var acctId in accountIds)
            {
                _demoActivityTracker.UnregisterDemoAccount(acctId);
            }

            _logger.LogInformation("Purged {Count} expired ephemeral demo sandbox session(s).", toDelete.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Opportunistic expired demo sandbox purge encountered an error.");
        }
        finally
        {
            CleanupLock.Release();
        }
    }

    private async Task DeleteUserAccountsAsync(Guid[] userIds, Guid[] accountIds, CancellationToken ct)
    {
        if (userIds.Length == 0 && accountIds.Length == 0)
        {
            return;
        }

        var targetGroups = accountIds.Select(EventGroups.Account).ToArray();

        await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

        await _dbContext.OutboxMessages
            .Where(m => targetGroups.Contains(m.TargetGroup))
            .ExecuteDeleteAsync(ct);

        await _dbContext.IdempotencyRecords
            .Where(r => accountIds.Contains(r.AccountId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.Trades
            .Where(t => accountIds.Contains(t.AccountId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.LedgerEntries
            .Where(l => accountIds.Contains(l.AccountId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.Orders
            .Where(o => accountIds.Contains(o.AccountId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.Positions
            .Where(p => accountIds.Contains(p.AccountId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.Friendships
            .Where(f => userIds.Contains(f.RequesterUserId) || userIds.Contains(f.AddresseeUserId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.RefreshTokens
            .Where(rt => userIds.Contains(rt.UserId))
            .ExecuteDeleteAsync(ct);

        await _dbContext.TradingAccounts
            .Where(a => accountIds.Contains(a.Id))
            .ExecuteDeleteAsync(ct);

        await _dbContext.Users
            .Where(u => userIds.Contains(u.Id))
            .ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
    }

    private string GetOrCreateLockedPasswordHash()
    {
        var existing = Volatile.Read(ref _cachedLockedPasswordHash);
        if (existing is not null)
        {
            return existing;
        }

        var computed = _passwordHasher.Hash($"Demo!{Guid.NewGuid():N}aA1");
        Volatile.Write(ref _cachedLockedPasswordHash, computed);
        return computed;
    }

    private (User User, TradingAccount Account) CreateUserAccount(
        Guid userId,
        Guid accountId,
        string email,
        string passwordHash,
        decimal initialBalance,
        DateTimeOffset createdAt,
        DateTimeOffset? updatedAt = null)
    {
        var user = User.Create(userId, email, passwordHash, createdAt).Value;
        var account = TradingAccount.Create(accountId, user.Id, "USD", initialBalance, createdAt, defaultLeverage: 5).Value;
        var deposit = LedgerEntry.Create(
            account.Id,
            LedgerEntryType.InitialDeposit,
            availableDelta: initialBalance,
            reservedDelta: 0m,
            positionMarginDelta: 0m,
            availableBalanceAfter: initialBalance,
            reservedBalanceAfter: 0m,
            positionMarginAfter: 0m,
            LedgerReferenceType.AccountProvisioning,
            account.Id,
            createdAt,
            "Initial virtual account funding.").Value;

        _dbContext.Users.Add(user);
        _dbContext.TradingAccounts.Add(account);
        _dbContext.LedgerEntries.Add(deposit);
        return (user, account);
    }

    private void AddAcceptedFriendship(Guid requesterId, Guid addresseeId, DateTimeOffset createdAt)
    {
        var f = Friendship.Create(requesterId, addresseeId, createdAt).Value;
        f.Accept(addresseeId, createdAt.AddMinutes(5));
        _dbContext.Friendships.Add(f);
    }

    private void SeedClosedRoundTrips(
        TradingAccount account,
        IEnumerable<(Instrument Inst, OrderSide Side, decimal Qty, decimal Entry, decimal Exit, int Lev, int HoursAgo)> roundTrips,
        Dictionary<(Guid AccountId, Guid InstrumentId), Position> positionsMap,
        DateTimeOffset now)
    {
        var idx = 0;
        foreach (var rt in roundTrips.OrderByDescending(x => x.HoursAgo))
        {
            idx++;
            var entryTime = now.AddHours(-rt.HoursAgo);
            var exitTime = entryTime.AddHours(6);
            if (exitTime > now.AddMinutes(-30))
            {
                exitTime = now.AddMinutes(-30);
            }

            var qty = QuantizeQty(rt.Qty, rt.Inst.LotSize, rt.Inst.MinQuantity);
            var entryPrice = QuantizePrice(rt.Entry, rt.Inst.TickSize);
            var exitPrice = QuantizePrice(rt.Exit, rt.Inst.TickSize);
            var closeSide = rt.Side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy;

            var position = GetOrCreatePosition(account.Id, rt.Inst.Id, rt.Lev, entryTime, positionsMap);

            ExecuteSimulatedFill(account, position, rt.Inst, rt.Side, qty, entryPrice, rt.Lev, reduceOnly: false, $"demo-open-{account.Id:N}-{idx}", entryTime);
            ExecuteSimulatedFill(account, position, rt.Inst, closeSide, qty, exitPrice, rt.Lev, reduceOnly: true, $"demo-close-{account.Id:N}-{idx}", exitTime);
        }
    }

    private void OpenPositionWithTpSl(
        TradingAccount account,
        Instrument instrument,
        OrderSide side,
        decimal qty,
        decimal entryPrice,
        int leverage,
        decimal? tpPrice,
        decimal? slPrice,
        Dictionary<(Guid AccountId, Guid InstrumentId), Position> positionsMap,
        DateTimeOffset entryTime)
    {
        var position = GetOrCreatePosition(account.Id, instrument.Id, leverage, entryTime, positionsMap);
        var entryOrder = ExecuteSimulatedFill(
            account,
            position,
            instrument,
            side,
            qty,
            entryPrice,
            leverage,
            reduceOnly: false,
            $"demo-live-{account.Id:N}-{instrument.Symbol}",
            entryTime,
            tpPrice,
            slPrice);

        var closeSide = side == OrderSide.Buy ? OrderSide.Sell : OrderSide.Buy;
        Guid? ocoGroupId = tpPrice.HasValue && slPrice.HasValue ? Guid.CreateVersion7() : null;

        if (tpPrice.HasValue)
        {
            var tpOrder = Order.Create(
                account.Id,
                instrument.Id,
                closeSide,
                OrderType.TakeProfit,
                qty,
                limitPrice: null,
                stopPrice: tpPrice.Value,
                effectiveCapPrice: null,
                initialReservedAmount: 0m,
                idempotencyKey: $"demo-tp-{account.Id:N}-{instrument.Symbol}",
                entryTime.AddSeconds(1),
                leverage: leverage,
                reduceOnly: true,
                isLiquidation: false,
                parentOrderId: entryOrder.Id,
                ocoGroupId: ocoGroupId).Value;
            _dbContext.Orders.Add(tpOrder);
        }

        if (slPrice.HasValue)
        {
            var slOrder = Order.Create(
                account.Id,
                instrument.Id,
                closeSide,
                OrderType.StopLoss,
                qty,
                limitPrice: null,
                stopPrice: slPrice.Value,
                effectiveCapPrice: null,
                initialReservedAmount: 0m,
                idempotencyKey: $"demo-sl-{account.Id:N}-{instrument.Symbol}",
                entryTime.AddSeconds(1),
                leverage: leverage,
                reduceOnly: true,
                isLiquidation: false,
                parentOrderId: entryOrder.Id,
                ocoGroupId: ocoGroupId).Value;
            _dbContext.Orders.Add(slOrder);
        }
    }

    private Position GetOrCreatePosition(
        Guid accountId,
        Guid instrumentId,
        int leverage,
        DateTimeOffset createdAt,
        Dictionary<(Guid AccountId, Guid InstrumentId), Position> positionsMap)
    {
        var key = (accountId, instrumentId);
        if (positionsMap.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var pos = Position.Create(accountId, instrumentId, createdAt, leverage).Value;
        positionsMap[key] = pos;
        _dbContext.Positions.Add(pos);
        return pos;
    }

    private Order ExecuteSimulatedFill(
        TradingAccount account,
        Position position,
        Instrument instrument,
        OrderSide side,
        decimal qty,
        decimal executionPrice,
        int leverage,
        bool reduceOnly,
        string idempotencyKey,
        DateTimeOffset timestamp,
        decimal? attachedTp = null,
        decimal? attachedSl = null)
    {
        var order = Order.Create(
            account.Id,
            instrument.Id,
            side,
            OrderType.Limit,
            qty,
            limitPrice: executionPrice,
            stopPrice: null,
            effectiveCapPrice: executionPrice,
            initialReservedAmount: 0m,
            idempotencyKey: idempotencyKey,
            timestamp,
            leverage: leverage,
            reduceOnly: reduceOnly,
            isLiquidation: false,
            takeProfitPrice: attachedTp,
            stopLossPrice: attachedSl).Value;

        var grossNotional = MoneyMath.FloorToScale(checked(qty * executionPrice));
        var feeAmount = _feeCalculator.CalculateFee(grossNotional, instrument.FeeRate);
        var pf = position.ApplyFuturesFill(side, qty, executionPrice, leverage, feeAmount, timestamp).Value;

        if (pf.ReleasedPositionMargin > 0m)
        {
            account.ReleasePositionMargin(pf.ReleasedPositionMargin, timestamp);
            AddLedger(account, LedgerEntryType.PositionMarginRelease, pf.ReleasedPositionMargin, 0m, -pf.ReleasedPositionMargin, order.Id, timestamp, $"Released position margin for {instrument.Symbol}.");
        }

        if (pf.RawRealizedPnl != 0m)
        {
            var absRes = account.ApplyRealizedPnl(pf.RawRealizedPnl, timestamp);
            var absorption = absRes.Value;
            AddLedger(account, pf.RawRealizedPnl > 0m ? LedgerEntryType.RealizedPnlCredit : LedgerEntryType.RealizedPnlDebit, checked(pf.RawRealizedPnl + absorption), 0m, 0m, order.Id, timestamp, $"Realized PnL on {instrument.Symbol}.");
            if (absorption > 0m)
            {
                AddLedger(account, LedgerEntryType.LiquidationInsuranceAbsorption, 0m, 0m, 0m, order.Id, timestamp, $"Insurance fund absorbed deficit of {absorption.ToString(CultureInfo.InvariantCulture)} USD.");
            }
        }

        if (feeAmount > 0m)
        {
            var feeRes = account.ChargeFee(feeAmount, timestamp);
            var feeAbsorption = feeRes.Value;
            AddLedger(account, LedgerEntryType.FeeCharge, checked(-feeAmount + feeAbsorption), 0m, 0m, order.Id, timestamp, $"Trading fee for {instrument.Symbol}.");
        }

        if (pf.AddedPositionMargin > 0m)
        {
            account.LockPositionMargin(pf.AddedPositionMargin, timestamp);
            AddLedger(account, LedgerEntryType.PositionMarginLock, -pf.AddedPositionMargin, 0m, pf.AddedPositionMargin, order.Id, timestamp, $"Locked {leverage}x initial margin for {instrument.Symbol}.");
        }

        order.ApplyFill(qty, executionPrice, 0m, timestamp);
        var trade = Trade.Create(order.Id, account.Id, instrument.Id, side, executionPrice, qty, grossNotional, feeAmount, pf.NetRealizedPnl, timestamp, isLiquidation: false).Value;

        _dbContext.Orders.Add(order);
        _dbContext.Trades.Add(trade);
        return order;
    }

    private void AddLedger(
        TradingAccount account,
        LedgerEntryType entryType,
        decimal availDelta,
        decimal reservedDelta,
        decimal posMarginDelta,
        Guid referenceId,
        DateTimeOffset timestamp,
        string description)
    {
        var entry = LedgerEntry.Create(
            account.Id,
            entryType,
            availDelta,
            reservedDelta,
            posMarginDelta,
            account.AvailableBalance,
            account.ReservedBalance,
            account.PositionMargin,
            LedgerReferenceType.Order,
            referenceId,
            timestamp,
            description).Value;
        _dbContext.LedgerEntries.Add(entry);
    }

    private decimal GetLiveReferencePrice(Instrument instrument, decimal fallback)
    {
        var quote = _marketDataProvider.GetLatestQuote(instrument.Symbol);
        if (quote is not null && quote.EffectiveMarkPrice > 0m)
        {
            return quote.EffectiveMarkPrice;
        }

        return fallback;
    }

    private static decimal QuantizePrice(decimal price, decimal tickSize) =>
        tickSize <= 0m ? price : Math.Max(tickSize, Math.Round(price / tickSize, MidpointRounding.AwayFromZero) * tickSize);

    private static decimal QuantizeQty(decimal qty, decimal lotSize, decimal minQty)
    {
        var q = lotSize <= 0m ? qty : Math.Floor(qty / lotSize) * lotSize;
        return Math.Max(minQty, q);
    }
}
