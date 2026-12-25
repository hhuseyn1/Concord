namespace Concord.Application.Realtime;

/// <summary>
/// Cuts off live connections that were authorized before the user lost access. Hub groups are only
/// checked when a connection joins them, so removing a member or disabling an account has to be
/// followed by a call here.
/// </summary>
public interface IRealtimeAccessRevoker
{
    /// <summary>Stops the user's open connections receiving events from the server and its channels.</summary>
    Task RevokeServerAccessAsync(Guid userId, Guid serverId);

    /// <summary>Closes the user's open connections whose session no longer exists. Call after deleting sessions.</summary>
    Task DisconnectRevokedSessionsAsync(Guid userId);
}
