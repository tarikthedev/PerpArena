using PerpArena.Application.Abstractions;

namespace PerpArena.Infrastructure.Persistence.Seeding;

public sealed class InMemoryDemoActivityTracker : IDemoActivityTracker
{
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(30);
    private long _lastActiveTicksUtc;

    public Guid PrimaryDemoUserId => DemoAccountConstants.PrimaryDemoUserId;

    public Guid PrimaryDemoAccountId => DemoAccountConstants.PrimaryDemoAccountId;

    public IReadOnlySet<Guid> NpcFriendAccountIds => DemoAccountConstants.NpcFriendAccountIds;

    public void MarkDemoActive() =>
        Interlocked.Exchange(ref _lastActiveTicksUtc, DateTimeOffset.UtcNow.UtcTicks);

    public bool IsDemoActive(DateTimeOffset utcNow)
    {
        var lastTicks = Interlocked.Read(ref _lastActiveTicksUtc);
        if (lastTicks == 0)
        {
            return false;
        }

        var lastActive = new DateTimeOffset(lastTicks, TimeSpan.Zero);
        return utcNow - lastActive <= ActiveWindow;
    }
}
