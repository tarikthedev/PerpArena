using Microsoft.Extensions.Options;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Options;
using PerpArena.Domain.Common;
using PerpArena.Domain.Social;

namespace PerpArena.Application.Modules.Social;

public sealed class SocialService : ISocialService
{
    private readonly ISocialRepository _socialRepository;
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly TradingOptions _tradingOptions;

    public SocialService(
        ISocialRepository socialRepository,
        IInstrumentRepository instrumentRepository,
        IMarketDataProvider marketDataProvider,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        IOptions<TradingOptions> tradingOptions)
    {
        _socialRepository = socialRepository;
        _instrumentRepository = instrumentRepository;
        _marketDataProvider = marketDataProvider;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _clock = clock;
        _tradingOptions = tradingOptions.Value;
    }

    public async Task<Result<FriendRequestItemDto>> SendFriendRequestAsync(
        SendFriendRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Error.Validation("social.email_required", "Friend email address is required.");
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var targetUser = await _socialRepository.FindUserByEmailAsync(normalizedEmail, cancellationToken);
        if (targetUser is null || !targetUser.IsActive)
        {
            return Error.NotFound("social.user_not_found", $"No user found with email '{normalizedEmail}'.");
        }

        if (targetUser.Id == _currentUser.UserId)
        {
            return Error.Validation("social.cannot_friend_self", "You cannot send a friend request to yourself.");
        }

        var now = _clock.UtcNow;
        var existing = await _socialRepository.GetByPairAsync(_currentUser.UserId, targetUser.Id, cancellationToken);

        if (existing is not null)
        {
            if (existing.Status == FriendshipStatus.Accepted)
            {
                return Error.Conflict("social.already_friends", "You are already friends with this user.");
            }

            if (existing.Status == FriendshipStatus.Pending)
            {
                // Reverse pending request => accept automatically for smooth UX.
                if (existing.AddresseeUserId == _currentUser.UserId)
                {
                    var acceptRes = existing.Accept(_currentUser.UserId, now);
                    if (acceptRes.IsFailure) return acceptRes.Error;
                    await _unitOfWork.SaveChangesAsync(cancellationToken);

                    return Result.Success(new FriendRequestItemDto(
                        existing.Id,
                        targetUser.Id,
                        FormatHandle(targetUser.Email),
                        "Incoming",
                        existing.Status.ToString(),
                        existing.CreatedAt));
                }

                return Error.Conflict("social.request_already_sent", "A friend request is already pending.");
            }

            // Declined previously: replace cleanly with a fresh request.
            _socialRepository.Remove(existing);
        }

        var createdResult = Friendship.Create(_currentUser.UserId, targetUser.Id, now);
        if (createdResult.IsFailure)
        {
            return createdResult.Error;
        }

        var friendship = createdResult.Value;
        _socialRepository.Add(friendship);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(new FriendRequestItemDto(
            friendship.Id,
            targetUser.Id,
            FormatHandle(targetUser.Email),
            "Outgoing",
            friendship.Status.ToString(),
            friendship.CreatedAt));
    }

    public async Task<Result<FriendRequestsResponse>> GetPendingRequestsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var userId = _currentUser.UserId;
        var friendships = await _socialRepository.GetUserFriendshipsAsync(userId, cancellationToken);
        var pending = friendships.Where(f => f.Status == FriendshipStatus.Pending).ToList();

        var otherIds = pending
            .Select(f => f.RequesterUserId == userId ? f.AddresseeUserId : f.RequesterUserId)
            .Distinct()
            .ToArray();

        var emailMap = otherIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _socialRepository.GetUserEmailsByIdsAsync(otherIds, cancellationToken);

        var incoming = new List<FriendRequestItemDto>();
        var outgoing = new List<FriendRequestItemDto>();

        foreach (var f in pending.OrderByDescending(x => x.CreatedAt))
        {
            var isIncoming = f.AddresseeUserId == userId;
            var otherId = isIncoming ? f.RequesterUserId : f.AddresseeUserId;
            var handle = FormatHandle(emailMap.GetValueOrDefault(otherId, "trader"));

            var item = new FriendRequestItemDto(
                f.Id,
                otherId,
                handle,
                isIncoming ? "Incoming" : "Outgoing",
                f.Status.ToString(),
                f.CreatedAt);

            if (isIncoming) incoming.Add(item);
            else outgoing.Add(item);
        }

        return Result.Success(new FriendRequestsResponse(incoming, outgoing));
    }

    public async Task<Result> AcceptRequestAsync(Guid friendshipId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Result.Failure(Error.Unauthorized("auth.unauthenticated", "Authentication is required."));
        }

        var friendship = await _socialRepository.GetByIdAsync(friendshipId, cancellationToken);
        if (friendship is null)
        {
            return Result.Failure(Error.NotFound("social.request_not_found", "Friend request was not found."));
        }

        var res = friendship.Accept(_currentUser.UserId, _clock.UtcNow);
        if (res.IsFailure)
        {
            return res;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DeclineOrCancelRequestAsync(Guid friendshipId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Result.Failure(Error.Unauthorized("auth.unauthenticated", "Authentication is required."));
        }

        var friendship = await _socialRepository.GetByIdAsync(friendshipId, cancellationToken);
        if (friendship is null)
        {
            return Result.Failure(Error.NotFound("social.request_not_found", "Friend request was not found."));
        }

        if (friendship.RequesterUserId != _currentUser.UserId && friendship.AddresseeUserId != _currentUser.UserId)
        {
            return Result.Failure(Error.Forbidden("social.forbidden_action", "You are not part of this friend request."));
        }

        _socialRepository.Remove(friendship);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> RemoveFriendAsync(Guid friendshipId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Result.Failure(Error.Unauthorized("auth.unauthenticated", "Authentication is required."));
        }

        var friendship = await _socialRepository.GetByIdAsync(friendshipId, cancellationToken);
        if (friendship is null)
        {
            return Result.Failure(Error.NotFound("social.friendship_not_found", "Friendship was not found."));
        }

        if (friendship.RequesterUserId != _currentUser.UserId && friendship.AddresseeUserId != _currentUser.UserId)
        {
            return Result.Failure(Error.Forbidden("social.forbidden_action", "You are not part of this friendship."));
        }

        _socialRepository.Remove(friendship);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<LeaderboardEntryDto>>> GetMyLeaderboardAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var entries = await ComputeLeaderboardForUserAsync(_currentUser.UserId, cancellationToken);
        return Result.Success(entries);
    }

    public async Task<IReadOnlyList<LeaderboardEntryDto>> ComputeLeaderboardForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var friendships = await _socialRepository.GetUserFriendshipsAsync(userId, cancellationToken);
        var accepted = friendships.Where(f => f.Status == FriendshipStatus.Accepted).ToList();

        var friendFriendshipMap = new Dictionary<Guid, Guid>();
        var participantIds = new List<Guid> { userId };
        foreach (var f in accepted)
        {
            var friendId = f.RequesterUserId == userId ? f.AddresseeUserId : f.RequesterUserId;
            if (!friendFriendshipMap.ContainsKey(friendId))
            {
                friendFriendshipMap[friendId] = f.Id;
                participantIds.Add(friendId);
            }
        }

        var emailMap = await _socialRepository.GetUserEmailsByIdsAsync(participantIds, cancellationToken);
        var accounts = await _socialRepository.GetAccountsByUserIdsAsync(participantIds, cancellationToken);
        var accountByUser = accounts.ToDictionary(a => a.UserId);
        var positions = await _socialRepository.GetPositionsByAccountIdsAsync(accounts.Select(a => a.Id), cancellationToken);

        var openInstIds = positions.Where(p => p.IsOpen).Select(p => p.InstrumentId).Distinct().ToArray();
        var symbolMap = openInstIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _instrumentRepository.GetSymbolsByIdsAsync(openInstIds, cancellationToken);

        var quotes = _marketDataProvider.GetAllLatestQuotes();
        var positionsByAccount = positions.GroupBy(p => p.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var initialBalance = _tradingOptions.InitialVirtualBalance;
        var now = _clock.UtcNow;

        var rawRows = new List<(Guid FriendshipId, Guid UserId, string Handle, bool IsCurrentUser, decimal Equity, decimal TotalPnl, decimal ReturnPct, decimal UnrealizedPnl, decimal RealizedPnl, bool IsInMarket)>();

        foreach (var participantId in participantIds)
        {
            if (!accountByUser.TryGetValue(participantId, out var account))
            {
                continue;
            }

            var userPositions = positionsByAccount.GetValueOrDefault(account.Id) ?? [];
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

            var totalEquity = checked(account.TotalBalance + unrealizedPnl);
            var totalPnl = checked(totalEquity - initialBalance);
            var returnPct = initialBalance > 0m
                ? MoneyMath.RoundHalfEven(checked((totalPnl / initialBalance) * 100m), 2)
                : 0m;

            rawRows.Add((
                FriendshipId: participantId == userId ? Guid.Empty : friendFriendshipMap.GetValueOrDefault(participantId),
                UserId: participantId,
                Handle: FormatHandle(emailMap.GetValueOrDefault(participantId, "trader")),
                IsCurrentUser: participantId == userId,
                Equity: totalEquity,
                TotalPnl: totalPnl,
                ReturnPct: returnPct,
                UnrealizedPnl: unrealizedPnl,
                RealizedPnl: realizedPnl,
                IsInMarket: isInMarket));
        }

        return rawRows
            .OrderByDescending(r => r.ReturnPct)
            .ThenByDescending(r => r.Equity)
            .Select((r, idx) => new LeaderboardEntryDto(
                r.FriendshipId,
                r.UserId,
                r.Handle,
                r.IsCurrentUser,
                idx + 1,
                r.Equity,
                r.TotalPnl,
                r.ReturnPct,
                r.UnrealizedPnl,
                r.RealizedPnl,
                r.IsInMarket,
                now))
            .ToList();
    }

    private static string FormatHandle(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "trader";
        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }
}
