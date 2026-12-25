using TradeCore.Domain.Common;

namespace TradeCore.Domain.Social;

public sealed class Friendship : Entity
{
    private Friendship()
    {
    }

    private Friendship(
        Guid id,
        Guid requesterUserId,
        Guid addresseeUserId,
        Guid userLowId,
        Guid userHighId,
        FriendshipStatus status,
        DateTimeOffset utcNow)
        : base(id)
    {
        RequesterUserId = requesterUserId;
        AddresseeUserId = addresseeUserId;
        UserLowId = userLowId;
        UserHighId = userHighId;
        Status = status;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid RequesterUserId { get; private set; }

    public Guid AddresseeUserId { get; private set; }

    public Guid UserLowId { get; private set; }

    public Guid UserHighId { get; private set; }

    public FriendshipStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static (Guid Low, Guid High) CanonicalPair(Guid a, Guid b) =>
        string.CompareOrdinal(a.ToString("D"), b.ToString("D")) < 0 ? (a, b) : (b, a);

    public static Result<Friendship> Create(
        Guid requesterUserId,
        Guid addresseeUserId,
        DateTimeOffset utcNow)
    {
        if (requesterUserId == Guid.Empty || addresseeUserId == Guid.Empty)
        {
            return Error.Validation("social.user_id_required", "User IDs are required.");
        }

        if (requesterUserId == addresseeUserId)
        {
            return Error.Validation("social.cannot_friend_self", "You cannot send a friend request to yourself.");
        }

        var (low, high) = CanonicalPair(requesterUserId, addresseeUserId);

        return Result.Success(new Friendship(
            Guid.CreateVersion7(),
            requesterUserId,
            addresseeUserId,
            low,
            high,
            FriendshipStatus.Pending,
            utcNow));
    }

    public Result Accept(Guid actingUserId, DateTimeOffset utcNow)
    {
        if (Status != FriendshipStatus.Pending)
        {
            return Result.Failure(Error.Conflict("social.not_pending", "Only pending friend requests can be accepted."));
        }

        if (actingUserId != AddresseeUserId)
        {
            return Result.Failure(Error.Forbidden("social.forbidden_action", "Only the recipient can accept this friend request."));
        }

        Status = FriendshipStatus.Accepted;
        UpdatedAt = utcNow;
        return Result.Success();
    }

    public Result Decline(Guid actingUserId, DateTimeOffset utcNow)
    {
        if (Status != FriendshipStatus.Pending)
        {
            return Result.Failure(Error.Conflict("social.not_pending", "Only pending friend requests can be declined."));
        }

        if (actingUserId != AddresseeUserId && actingUserId != RequesterUserId)
        {
            return Result.Failure(Error.Forbidden("social.forbidden_action", "You are not part of this friend request."));
        }

        Status = FriendshipStatus.Declined;
        UpdatedAt = utcNow;
        return Result.Success();
    }
}
