using Concord.Application.Enums;
using Concord.Infrastructure.Context;
using Livekit.Server.Sdk.Dotnet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Concord.Infrastructure.Services;

/// <summary>Applies membership and moderation changes to people already in a server's voice channels.</summary>
public class ServerVoiceService(
    ApplicationDbContext context,
    PermissionService permissionService,
    RoomServiceClient roomServiceClient,
    ILogger<ServerVoiceService> logger)
{
    private readonly ApplicationDbContext _context = context;
    private readonly PermissionService _permissionService = permissionService;
    private readonly RoomServiceClient _roomServiceClient = roomServiceClient;
    private readonly ILogger<ServerVoiceService> _logger = logger;

    /// <summary>Lets the user speak in the server's live calls, or not, according to their role, mute and timeout.</summary>
    public async Task ApplySpeakPermissionAsync(Guid serverId, Guid userId)
    {
        var canPublish = (await _permissionService.ResolveAsync(userId, serverId)).Has(ServerPermission.Speak);

        foreach (var room in await GetLiveVoiceRoomsAsync(serverId))
        {
            try
            {
                await _roomServiceClient.UpdateParticipant(new UpdateParticipantRequest
                {
                    Room = room,
                    Identity = userId.ToString(),
                    Permission = new ParticipantPermission
                    {
                        CanSubscribe = true,
                        CanPublish = canPublish,
                        CanPublishData = canPublish
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not update LiveKit permissions for {UserId} in room {Room}", userId, room);
            }
        }
    }

    public async Task DisconnectAsync(Guid serverId, Guid userId)
    {
        foreach (var room in await GetLiveVoiceRoomsAsync(serverId))
        {
            try
            {
                await _roomServiceClient.RemoveParticipant(new RoomParticipantIdentity
                {
                    Room = room,
                    Identity = userId.ToString()
                });
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not remove {UserId} from LiveKit room {Room}", userId, room);
            }
        }
    }

    private async Task<List<string>> GetLiveVoiceRoomsAsync(Guid serverId)
    {
        var voiceChannelIds = await _context.Channels
            .Where(channel => channel.ServerId == serverId && channel.Type == ChannelType.Voice)
            .Select(channel => channel.Id)
            .ToListAsync();

        if (voiceChannelIds.Count == 0)
            return [];

        var request = new ListRoomsRequest();
        request.Names.AddRange(voiceChannelIds.Select(id => id.ToString()));

        try
        {
            var response = await _roomServiceClient.ListRooms(request);

            return response.Rooms.Select(room => room.Name).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not list LiveKit rooms for server {ServerId}; skipping live voice enforcement", serverId);

            return [];
        }
    }
}
