using System.IdentityModel.Tokens.Jwt;
using Concord.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Hubs;

[Authorize]
public class VoiceHub(ChannelsService channelsService) : Hub
{
    private readonly ChannelsService _channelsService = channelsService;

    public async Task JoinChannel(Guid channelId)
    {
        try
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
        catch (Exception ex)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task LeaveChannel(Guid channelId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Channel:{channelId}");
    }
}
