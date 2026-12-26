namespace PerpArena.Application.Abstractions;

public interface IDemoActivityTracker
{
    string DemoSandboxEmailSuffix { get; }

    IReadOnlySet<Guid> NpcFriendAccountIds { get; }

    void MarkDemoAccountActive(Guid accountId);

    void UnregisterDemoAccount(Guid accountId);

    bool IsTrackedDemoAccount(Guid accountId);

    Guid[] GetActiveDemoAccountIds(DateTimeOffset utcNow);
}
