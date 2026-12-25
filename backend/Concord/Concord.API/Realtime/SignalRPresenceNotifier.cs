using Concord.API.Hubs;
using Concord.Application.Enums;
using Concord.Application.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Realtime;

public class SignalRPresenceNotifier(IHubContext<PresenceHub> hubContext) : IPresenceRealtimeNotifier
{
    private readonly IHubContext<PresenceHub> _hubContext = hubContext;

    public async Task PresenceChangedAsync(IReadOnlyCollection<Guid> audienceUserIds, Guid userId, PresenceStatus status, DateTime? lastSeenAt)
    {
        if (audienceUserIds.Count == 0)
            return;

        await _hubContext.Clients.Users(audienceUserIds.Select(id => id.ToString()).ToList())
            .SendAsync("PresenceChanged", new { userId, status, lastSeenAt });
    }
}
