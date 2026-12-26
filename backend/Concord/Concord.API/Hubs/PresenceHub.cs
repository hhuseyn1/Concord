using System.IdentityModel.Tokens.Jwt;
using Concord.Application.Enums;
using Concord.Application.Realtime;
using Concord.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Hubs;

[Authorize]
public class PresenceHub(
    PresenceService presenceService,
    PresenceVisibilityService presenceVisibilityService,
    IPresenceRealtimeNotifier realtimeNotifier) : Hub
{
    private readonly PresenceService _presenceService = presenceService;
    private readonly PresenceVisibilityService _presenceVisibilityService = presenceVisibilityService;
    private readonly IPresenceRealtimeNotifier _realtimeNotifier = realtimeNotifier;

    public override async Task OnConnectedAsync()
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        var userId = Guid.TryParse(claimedUserId, out Guid parsedUserId) ? parsedUserId : throw new UnauthorizedAccessException();

        await BroadcastAsync(userId, await _presenceService.HandleConnectAsync(userId));

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        var userId = Guid.TryParse(claimedUserId, out Guid parsedUserId) ? parsedUserId : throw new UnauthorizedAccessException();

        await BroadcastAsync(userId, await _presenceService.HandleDisconnectAsync(userId));

        await base.OnDisconnectedAsync(exception);
    }

    public async Task Heartbeat()
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        var userId = Guid.TryParse(claimedUserId, out Guid parsedUserId) ? parsedUserId : throw new UnauthorizedAccessException();

        await _presenceService.RenewConnectionAsync(userId);
    }

    public async Task SetStatus(PresenceStatus status)
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        var userId = Guid.TryParse(claimedUserId, out Guid parsedUserId) ? parsedUserId : throw new UnauthorizedAccessException();

        await BroadcastAsync(userId, await _presenceService.SetStatusAsync(userId, status));
    }

    private async Task BroadcastAsync(Guid userId, PresenceChange? change)
    {
        if (change is null)
            return;

        var audience = await _presenceVisibilityService.GetAudienceAsync(userId);

        await _realtimeNotifier.PresenceChangedAsync(audience, userId, change.Status, change.LastSeenAt);
    }
}
