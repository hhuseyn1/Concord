using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Realtime;

/// <summary>Open hub connections on this API instance, by user.</summary>
public class HubConnectionTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Dictionary<string, TrackedConnection>> _connectionsByUser = [];

    public void Add(Guid userId, Guid? sessionId, Type hubType, HubCallerContext context)
    {
        lock (_lock)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
                _connectionsByUser[userId] = connections = [];

            connections[context.ConnectionId] = new TrackedConnection(sessionId, hubType, context);
        }
    }

    public void Remove(Guid userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
                return;

            connections.Remove(connectionId);

            if (connections.Count == 0)
                _connectionsByUser.Remove(userId);
        }
    }

    public List<TrackedConnection> GetConnections(Guid userId)
    {
        lock (_lock)
        {
            return _connectionsByUser.TryGetValue(userId, out var connections) ? [.. connections.Values] : [];
        }
    }

    public record TrackedConnection(Guid? SessionId, Type HubType, HubCallerContext Context);
}
