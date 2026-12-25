using Concord.Application.Enums;

namespace Concord.Application.Realtime;

public interface IPresenceRealtimeNotifier
{
    Task PresenceChangedAsync(IReadOnlyCollection<Guid> audienceUserIds, Guid userId, PresenceStatus status, DateTime? lastSeenAt);
}
