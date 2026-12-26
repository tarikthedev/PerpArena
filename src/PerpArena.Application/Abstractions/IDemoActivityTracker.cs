namespace PerpArena.Application.Abstractions;

public interface IDemoActivityTracker
{
    Guid PrimaryDemoUserId { get; }

    Guid PrimaryDemoAccountId { get; }

    IReadOnlySet<Guid> NpcFriendAccountIds { get; }

    void MarkDemoActive();

    bool IsDemoActive(DateTimeOffset utcNow);
}
