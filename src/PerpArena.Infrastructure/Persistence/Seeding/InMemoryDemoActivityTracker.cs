using System.Collections.Concurrent;
using PerpArena.Application.Abstractions;

namespace PerpArena.Infrastructure.Persistence.Seeding;

public sealed class InMemoryDemoActivityTracker : IDemoActivityTracker
{
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<Guid, long> _activeDemoTicks = new();

    public string DemoSandboxEmailSuffix => DemoAccountConstants.SandboxEmailSuffix;

    public IReadOnlySet<Guid> NpcFriendAccountIds => DemoAccountConstants.NpcFriendAccountIds;

    public void MarkDemoAccountActive(Guid accountId) =>
        _activeDemoTicks[accountId] = DateTimeOffset.UtcNow.UtcTicks;

    public void UnregisterDemoAccount(Guid accountId) =>
        _activeDemoTicks.TryRemove(accountId, out _);

    public bool IsTrackedDemoAccount(Guid accountId) =>
        _activeDemoTicks.ContainsKey(accountId);

    public Guid[] GetActiveDemoAccountIds(DateTimeOffset utcNow)
    {
        if (_activeDemoTicks.IsEmpty)
        {
            return [];
        }

        var active = new List<Guid>();
        foreach (var kvp in _activeDemoTicks)
        {
            var lastActive = new DateTimeOffset(kvp.Value, TimeSpan.Zero);
            if (utcNow - lastActive > ActiveWindow)
            {
                _activeDemoTicks.TryRemove(kvp);
            }
            else
            {
                active.Add(kvp.Key);
            }
        }

        return [.. active];
    }
}
