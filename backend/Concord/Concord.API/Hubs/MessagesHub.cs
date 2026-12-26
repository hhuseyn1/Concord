using System.IdentityModel.Tokens.Jwt;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Hubs;

[Authorize]
public class MessagesHub(ChannelsService channelsService) : Hub
{
    private readonly ChannelsService _channelsService = channelsService;

    public async Task JoinChannel(Guid channelId)
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        var userId = Guid.TryParse(claimedUserId, out Guid parsedUserId) ? parsedUserId : throw new UnauthorizedAccessException();

        await _channelsService.AssertChannelMemberAsync(userId, channelId);

        await Groups.AddToGroupAsync(Context.ConnectionId, $"Channel:{channelId}");

        // Access may have been revoked between the check and the join.
        try
        {
            await _channelsService.AssertChannelMemberAsync(userId, channelId);
        }
        catch
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Channel:{channelId}");
            throw;
        }
    }

    public async Task LeaveChannel(Guid channelId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Channel:{channelId}");
    }

    public async Task Typing(Guid channelId)
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        if (!Guid.TryParse(claimedUserId, out Guid userId))
            return;

        if (!await CanReadChannelAsync(userId, channelId))
            return;

        await Clients.OthersInGroup($"Channel:{channelId}").SendAsync("UserTyping", new { channelId, userId });
    }

    public async Task StopTyping(Guid channelId)
    {
        var claimedUserId = Context.User?.Claims.FirstOrDefault(claim => claim.Type == JwtRegisteredClaimNames.Sub)?.Value;
        if (!Guid.TryParse(claimedUserId, out Guid userId))
            return;

        if (!await CanReadChannelAsync(userId, channelId))
            return;

        await Clients.OthersInGroup($"Channel:{channelId}").SendAsync("UserStoppedTyping", new { channelId, userId });
    }

    private async Task<bool> CanReadChannelAsync(Guid userId, Guid channelId)
    {
        try
        {
            await _channelsService.AssertChannelMemberAsync(userId, channelId);
            return true;
        }
        catch (Exception ex) when (ex is ForbiddenException or NotFoundException)
        {
            return false;
        }
    }
}
