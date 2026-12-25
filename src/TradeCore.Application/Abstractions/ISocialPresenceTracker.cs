namespace TradeCore.Application.Abstractions;

public interface ISocialPresenceTracker
{
    void TrackConnected(Guid accountId, Guid userId, string connectionId);

    void TrackDisconnected(string connectionId);

    IReadOnlyList<(Guid AccountId, Guid UserId)> GetConnectedUsers();
}
