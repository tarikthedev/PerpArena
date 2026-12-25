using Microsoft.EntityFrameworkCore;
using TradeCore.Application.Abstractions;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Identity;
using TradeCore.Domain.Portfolio;
using TradeCore.Domain.Social;

namespace TradeCore.Infrastructure.Persistence.Repositories;

public sealed class SocialRepository : ISocialRepository
{
    private readonly TradeCoreDbContext _dbContext;

    public SocialRepository(TradeCoreDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<User?> FindUserByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        _dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetUserEmailsByIdsAsync(
        IEnumerable<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<Guid, string>();

        return await _dbContext.Users
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);
    }

    public Task<Friendship?> GetByIdAsync(Guid friendshipId, CancellationToken cancellationToken = default) =>
        _dbContext.Friendships.SingleOrDefaultAsync(f => f.Id == friendshipId, cancellationToken);

    public Task<Friendship?> GetByPairAsync(Guid userA, Guid userB, CancellationToken cancellationToken = default)
    {
        var (low, high) = Friendship.CanonicalPair(userA, userB);
        return _dbContext.Friendships
            .SingleOrDefaultAsync(f => f.UserLowId == low && f.UserHighId == high, cancellationToken);
    }

    public async Task<IReadOnlyList<Friendship>> GetUserFriendshipsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.Friendships
            .AsNoTracking()
            .Where(f => f.RequesterUserId == userId || f.AddresseeUserId == userId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TradingAccount>> GetAccountsByUserIdsAsync(
        IEnumerable<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return [];

        return await _dbContext.TradingAccounts
            .AsNoTracking()
            .Where(a => ids.Contains(a.UserId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Position>> GetPositionsByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default)
    {
        var ids = accountIds.Distinct().ToArray();
        if (ids.Length == 0) return [];

        return await _dbContext.Positions
            .AsNoTracking()
            .Where(p => ids.Contains(p.AccountId))
            .ToListAsync(cancellationToken);
    }

    public void Add(Friendship friendship) => _dbContext.Friendships.Add(friendship);

    public void Remove(Friendship friendship) => _dbContext.Friendships.Remove(friendship);
}
