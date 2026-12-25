using Microsoft.Extensions.Options;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Modules.Portfolio;
using TradeCore.Application.Options;
using TradeCore.Domain.Common;
using TradeCore.Domain.Social;

namespace TradeCore.Application.Modules.Analytics;

public sealed class AnalyticsService : IAnalyticsService
{
    private const int RecentTradesLimit = 50;

    private readonly ISocialRepository _socialRepository;
    private readonly IAnalyticsRepository _analyticsRepository;
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly TradingOptions _tradingOptions;

    public AnalyticsService(
        ISocialRepository socialRepository,
        IAnalyticsRepository analyticsRepository,
        IInstrumentRepository instrumentRepository,
        IMarketDataProvider marketDataProvider,
        ICurrentUser currentUser,
        IClock clock,
        IOptions<TradingOptions> tradingOptions)
    {
        _socialRepository = socialRepository;
        _analyticsRepository = analyticsRepository;
        _instrumentRepository = instrumentRepository;
        _marketDataProvider = marketDataProvider;
        _currentUser = currentUser;
        _clock = clock;
        _tradingOptions = tradingOptions.Value;
    }

    public async Task<Result<MyAnalyticsResponse>> GetMyAnalyticsAsync(CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var userId = _currentUser.UserId;
        var accounts = await _socialRepository.GetAccountsByUserIdsAsync([userId], cancellationToken);
        var account = accounts.FirstOrDefault();
        if (account is null)
        {
            return Error.NotFound("account.not_found", "Trading account was not found.");
        }

        var emailMap = await _socialRepository.GetUserEmailsByIdsAsync([userId], cancellationToken);
        var positions = await _socialRepository.GetPositionsByAccountIdsAsync([account.Id], cancellationToken);
        var trades = await _analyticsRepository.GetTradesByAccountIdsAsync([account.Id], cancellationToken);
        var ledger = await _analyticsRepository.GetWalletChangingLedgerEntriesByAccountIdsAsync([account.Id], cancellationToken);

        var instrumentIds = positions.Where(p => p.IsOpen).Select(p => p.InstrumentId)
            .Concat(trades.Select(t => t.InstrumentId))
            .Distinct()
            .ToArray();

        var symbolMap = instrumentIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _instrumentRepository.GetSymbolsByIdsAsync(instrumentIds, cancellationToken);

        var quotes = _marketDataProvider.GetAllLatestQuotes();
        var realizedPnl = positions.Sum(p => p.CumulativeRealizedPnl);
        var unrealizedPnl = 0m;
        var isInMarket = false;

        foreach (var pos in positions.Where(p => p.IsOpen))
        {
            isInMarket = true;
            var symbol = symbolMap.GetValueOrDefault(pos.InstrumentId);
            if (string.IsNullOrEmpty(symbol)) continue;
            var quote = quotes.GetValueOrDefault(symbol);
            if (quote is null) continue;
            unrealizedPnl = checked(unrealizedPnl + pos.CalculateUnrealizedPnl(quote.EffectiveMarkPrice));
        }

        var bundle = PerformanceAnalyticsCalculator.Compute(
            userId: userId,
            handle: FormatHandle(emailMap.GetValueOrDefault(userId, "trader")),
            isCurrentUser: true,
            isInMarket: isInMarket,
            initialBalance: _tradingOptions.InitialVirtualBalance,
            walletBalance: account.TotalBalance,
            unrealizedPnl: unrealizedPnl,
            accountRealizedPnl: realizedPnl,
            accountCreatedAt: account.CreatedAt,
            now: _clock.UtcNow,
            tradesAscending: trades,
            walletLedgerAscending: ledger,
            symbolMap: symbolMap);

        var recentTrades = trades
            .OrderByDescending(t => t.SequenceNumber)
            .Take(RecentTradesLimit)
            .Select(t => new TradeDto(
                t.Id,
                t.SequenceNumber,
                t.OrderId,
                t.InstrumentId,
                symbolMap.GetValueOrDefault(t.InstrumentId, string.Empty),
                t.Side.ToString(),
                t.ExecutionPrice,
                t.Quantity,
                t.GrossAmount,
                t.FeeAmount,
                t.RealizedPnl,
                t.IsLiquidation,
                t.ExecutedAt))
            .ToList();

        return Result.Success(new MyAnalyticsResponse(
            bundle.Overview with { Rank = 1 },
            bundle.LongStats,
            bundle.ShortStats,
            bundle.SymbolBreakdown,
            recentTrades));
    }

    public async Task<Result<IReadOnlyList<PerformanceAnalyticsDto>>> GetFriendsAnalyticsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var userId = _currentUser.UserId;
        var friendships = await _socialRepository.GetUserFriendshipsAsync(userId, cancellationToken);
        var accepted = friendships.Where(f => f.Status == FriendshipStatus.Accepted).ToList();

        var participantIds = new List<Guid> { userId };
        foreach (var f in accepted)
        {
            var friendId = f.RequesterUserId == userId ? f.AddresseeUserId : f.RequesterUserId;
            if (!participantIds.Contains(friendId))
            {
                participantIds.Add(friendId);
            }
        }

        var ranked = await ComputeRankedAnalyticsAsync(userId, participantIds, cancellationToken);
        return Result.Success(ranked);
    }

    public async Task<Result<PerformanceAnalyticsDto>> GetFriendAnalyticsByIdAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var userId = _currentUser.UserId;
        if (targetUserId != userId)
        {
            var friendship = await _socialRepository.GetByPairAsync(userId, targetUserId, cancellationToken);
            if (friendship is null || friendship.Status != FriendshipStatus.Accepted)
            {
                return Error.Forbidden("social.not_friends", "You can only view performance analytics for accepted friends.");
            }
        }

        var results = await ComputeRankedAnalyticsAsync(userId, [targetUserId], cancellationToken);
        var match = results.FirstOrDefault();
        if (match is null)
        {
            return Error.NotFound("account.not_found", "Trader account was not found.");
        }

        return Result.Success(match);
    }

    private async Task<IReadOnlyList<PerformanceAnalyticsDto>> ComputeRankedAnalyticsAsync(
        Guid currentUserId,
        IReadOnlyList<Guid> participantIds,
        CancellationToken cancellationToken)
    {
        var emailMap = await _socialRepository.GetUserEmailsByIdsAsync(participantIds, cancellationToken);
        var accounts = await _socialRepository.GetAccountsByUserIdsAsync(participantIds, cancellationToken);
        var accountByUser = accounts.ToDictionary(a => a.UserId);
        var accountIds = accounts.Select(a => a.Id).ToArray();

        var positions = await _socialRepository.GetPositionsByAccountIdsAsync(accountIds, cancellationToken);
        var trades = await _analyticsRepository.GetTradesByAccountIdsAsync(accountIds, cancellationToken);
        var ledger = await _analyticsRepository.GetWalletChangingLedgerEntriesByAccountIdsAsync(accountIds, cancellationToken);

        var openInstIds = positions.Where(p => p.IsOpen).Select(p => p.InstrumentId).Distinct().ToArray();
        var symbolMap = openInstIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _instrumentRepository.GetSymbolsByIdsAsync(openInstIds, cancellationToken);

        var quotes = _marketDataProvider.GetAllLatestQuotes();
        var positionsByAccount = positions.GroupBy(p => p.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var tradesByAccount = trades.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var ledgerByAccount = ledger.GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.ToList());

        var initialBalance = _tradingOptions.InitialVirtualBalance;
        var now = _clock.UtcNow;
        var rows = new List<PerformanceAnalyticsDto>(participantIds.Count);

        foreach (var participantId in participantIds)
        {
            if (!accountByUser.TryGetValue(participantId, out var account))
            {
                continue;
            }

            var userPositions = positionsByAccount.GetValueOrDefault(account.Id) ?? [];
            var userTrades = tradesByAccount.GetValueOrDefault(account.Id) ?? [];
            var userLedger = ledgerByAccount.GetValueOrDefault(account.Id) ?? [];

            var realizedPnl = userPositions.Sum(p => p.CumulativeRealizedPnl);
            var unrealizedPnl = 0m;
            var isInMarket = false;

            foreach (var pos in userPositions.Where(p => p.IsOpen))
            {
                isInMarket = true;
                var symbol = symbolMap.GetValueOrDefault(pos.InstrumentId);
                if (string.IsNullOrEmpty(symbol)) continue;
                var quote = quotes.GetValueOrDefault(symbol);
                if (quote is null) continue;
                unrealizedPnl = checked(unrealizedPnl + pos.CalculateUnrealizedPnl(quote.EffectiveMarkPrice));
            }

            // Pass symbolMap: null for friend payloads so no per-symbol data is ever computed or exposed.
            var bundle = PerformanceAnalyticsCalculator.Compute(
                userId: participantId,
                handle: FormatHandle(emailMap.GetValueOrDefault(participantId, "trader")),
                isCurrentUser: participantId == currentUserId,
                isInMarket: isInMarket,
                initialBalance: initialBalance,
                walletBalance: account.TotalBalance,
                unrealizedPnl: unrealizedPnl,
                accountRealizedPnl: realizedPnl,
                accountCreatedAt: account.CreatedAt,
                now: now,
                tradesAscending: userTrades,
                walletLedgerAscending: userLedger,
                symbolMap: null);

            rows.Add(bundle.Overview);
        }

        return rows
            .OrderByDescending(r => r.ReturnPercent)
            .ThenByDescending(r => r.TotalEquity)
            .Select((r, idx) => r with { Rank = idx + 1 })
            .ToList();
    }

    private static string FormatHandle(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "trader";
        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }
}
