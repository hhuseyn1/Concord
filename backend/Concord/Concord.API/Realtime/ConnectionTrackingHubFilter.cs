using System.IdentityModel.Tokens.Jwt;
using Concord.Infrastructure.Context;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Concord.API.Realtime;

public class ConnectionTrackingHubFilter(HubConnectionTracker tracker) : IHubFilter
{
    private readonly HubConnectionTracker _tracker = tracker;

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        if (TryGetUserId(context.Context, out var userId))
        {
            Guid? sessionId = TryGetId(context.Context, JwtRegisteredClaimNames.Sid, out var id) ? id : null;

            _tracker.Add(userId, sessionId, context.Hub.GetType(), context.Context);

            // Checked after tracking: a session revoked while this connection was being set up is
            // caught either here or by DisconnectRevokedSessionsAsync.
            var db = context.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            if (!await db.Sessions.AnyAsync(session => session.Id == sessionId && session.UserId == userId))
            {
                context.Context.Abort();
                return;
            }
        }

        await next(context);
    }

    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        if (TryGetUserId(context.Context, out var userId))
            _tracker.Remove(userId, context.Context.ConnectionId);

        await next(context, exception);
    }

    private static bool TryGetUserId(HubCallerContext context, out Guid userId) =>
        TryGetId(context, JwtRegisteredClaimNames.Sub, out userId);

    private static bool TryGetId(HubCallerContext context, string claimType, out Guid id) =>
        Guid.TryParse(context.User?.FindFirst(claimType)?.Value, out id);
}
