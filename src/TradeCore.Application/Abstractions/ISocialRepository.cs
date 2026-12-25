using TradeCore.Domain.Accounts;
using TradeCore.Domain.Identity;
using TradeCore.Domain.Portfolio;
using TradeCore.Domain.Social;

namespace TradeCore.Application.Abstractions;

public interface ISocialRepository
{
    Task<User?> FindUserByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, string>> GetUserEmailsByIdsAsync(
        IEnumerable<Guid> userIds,
        CancellationToken cancellationToken = default);

    Task<Friendship?> GetByIdAsync(Guid friendshipId, CancellationToken cancellationToken = default);

    Task<Friendship?> GetByPairAsync(Guid userA, Guid userB, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Friendship>> GetUserFriendshipsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TradingAccount>> GetAccountsByUserIdsAsync(
        IEnumerable<Guid> userIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Position>> GetPositionsByAccountIdsAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken cancellationToken = default);

    void Add(Friendship friendship);

    void Remove(Friendship friendship);
}
