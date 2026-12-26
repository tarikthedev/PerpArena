using System.Collections.Concurrent;
using PerpArena.Application.Abstractions;

namespace PerpArena.Infrastructure.Realtime;

public sealed class InMemorySocialPresenceTracker : ISocialPresenceTracker
{
    private readonly ConcurrentDictionary<string, (Guid AccountId, Guid UserId)> _connections = new();

    public void TrackConnected(Guid accountId, Guid userId, string connectionId)
    {
        if (accountId == Guid.Empty || userId == Guid.Empty || string.IsNullOrEmpty(connectionId))
        {
            return;
        }

        _connections[connectionId] = (accountId, userId);
    }

    public void TrackDisconnected(string connectionId)
    {
        if (string.IsNullOrEmpty(connectionId))
        {
            return;
        }

        _connections.TryRemove(connectionId, out _);
    }

    public IReadOnlyList<(Guid AccountId, Guid UserId)> GetConnectedUsers() =>
        _connections.Values
            .Distinct()
            .ToList();
}
