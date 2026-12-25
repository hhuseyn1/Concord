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
            _tracker.Add(userId, context.Hub.GetType(), context.Context);

            // Checked after tracking: an account disabled while this connection was being set up is
            // caught either here or by DisconnectUserAsync.
            var db = context.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            if (await db.Users.AnyAsync(user => user.Id == userId && user.Disabled != null))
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
        Guid.TryParse(context.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out userId);
}
