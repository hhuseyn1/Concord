using System.Security.Cryptography;
using System.Text;
using Concord.Application.Enums;
using Concord.Application.Models;
using Concord.Application.Realtime;
using Concord.Domain.Entities;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Context;
using Concord.Infrastructure.Extensions;
using Concord.Infrastructure.Settings;
using Google.Protobuf;
using Livekit.Server.Sdk.Dotnet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Concord.Infrastructure.Services;

public class VoiceService(
    ApplicationDbContext context,
    ChannelsService channelsService,
    DirectMessagesService directMessagesService,
    FriendsService friendsService,
    ServerVoiceService serverVoiceService,
    PermissionService permissionService,
    RoomServiceClient roomServiceClient,
    IOptions<LiveKitSettings> liveKitOptions,
    IVoiceRealtimeNotifier realtimeNotifier)
{
    public const string DirectCallRoomPrefix = "dm:";

    // Only has to last until the client joins; LiveKit renews it for people in the room. A longer life
    // would let someone who was removed walk back in with a saved token.
    private static readonly TimeSpan JoinTokenLifetime = TimeSpan.FromMinutes(5);

    private static readonly JsonParser WebhookParser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    private readonly ApplicationDbContext _context = context;
    private readonly ChannelsService _channelsService = channelsService;
    private readonly DirectMessagesService _directMessagesService = directMessagesService;
    private readonly FriendsService _friendsService = friendsService;
    private readonly ServerVoiceService _serverVoiceService = serverVoiceService;
    private readonly PermissionService _permissionService = permissionService;
    private readonly RoomServiceClient _roomServiceClient = roomServiceClient;
    private readonly LiveKitSettings _liveKitSettings = liveKitOptions.Value;
    private readonly IVoiceRealtimeNotifier _realtimeNotifier = realtimeNotifier;

    public async Task<VoiceTokenResponse> GenerateTokenAsync(Guid userId, Guid channelId)
    {
        var channel = await _channelsService.AssertChannelPermissionAsync(userId, channelId, ServerPermission.Connect);

        if (channel.Type != ChannelType.Voice)
            throw new ChannelNotVoiceException();

        var canSpeak = (await _permissionService.ResolveAsync(userId, channel.ServerId)).Has(ServerPermission.Speak);

        return await MintTokenAsync(userId, channelId.ToString(), canSpeak);
    }

    public async Task<List<VoiceParticipantSummary>> GetParticipantsAsync(Guid userId, Guid channelId)
    {
        var channel = await _channelsService.AssertChannelMemberAsync(userId, channelId);

        if (channel.Type != ChannelType.Voice)
            throw new ChannelNotVoiceException();

        return await ListParticipantsAsync(channelId.ToString());
    }

    public async Task<VoiceTokenResponse> GenerateDirectCallTokenAsync(Guid userId, Guid conversationId)
    {
        var conversation = await _directMessagesService.AssertConversationAccessAsync(userId, conversationId);

        if (await _friendsService.AreBlockedAsync(conversation.UserAId, conversation.UserBId))
            throw new UserBlockedException();

        var hasAcceptedCall = await _context.Calls.AnyAsync(call =>
            call.ConversationId == conversationId && call.Status == CallStatus.Accepted);

        if (!hasAcceptedCall)
            throw new NoActiveCallException();

        return await MintTokenAsync(userId, DirectCallRoomPrefix + conversationId);
    }

    public async Task<List<VoiceParticipantSummary>> GetDirectCallParticipantsAsync(Guid userId, Guid conversationId)
    {
        await _directMessagesService.AssertConversationAccessAsync(userId, conversationId);

        return await ListParticipantsAsync(DirectCallRoomPrefix + conversationId);
    }

    public async Task<bool> HandleWebhookAsync(byte[] rawBody, string authHeader)
    {
        WebhookEvent webhookEvent;

        try
        {
            webhookEvent = VerifyAndParseWebhook(rawBody, authHeader);
        }
        catch (Exception)
        {
            return false;
        }

        if (webhookEvent.Room is null || webhookEvent.Participant is null)
            return true;

        if (!Guid.TryParse(webhookEvent.Participant.Identity, out var userId))
            return true;

        var roomName = webhookEvent.Room.Name;

        if (roomName.StartsWith(DirectCallRoomPrefix, StringComparison.Ordinal))
        {
            if (!Guid.TryParse(roomName[DirectCallRoomPrefix.Length..], out var conversationId))
                return true;

            var (userAId, userBId) = await _directMessagesService.GetConversationParticipantsAsync(conversationId);

            switch (webhookEvent.Event)
            {
                case "participant_joined":
                    await _realtimeNotifier.DirectCallParticipantJoinedAsync(userAId, userBId, conversationId, userId);
                    break;

                case "participant_left":
                    await _realtimeNotifier.DirectCallParticipantLeftAsync(userAId, userBId, conversationId, userId);
                    break;
            }

            return true;
        }

        if (!Guid.TryParse(roomName, out var channelId))
            return true;

        switch (webhookEvent.Event)
        {
            case "participant_joined":
                if (await GetConnectableChannelAsync(userId, channelId) is not { } channel)
                {
                    await _roomServiceClient.RemoveParticipant(new RoomParticipantIdentity
                    {
                        Room = roomName,
                        Identity = webhookEvent.Participant.Identity
                    });
                    break;
                }

                // The token may date from before a mute or timeout.
                await _serverVoiceService.ApplySpeakPermissionAsync(channel.ServerId, userId);

                await _realtimeNotifier.VoiceParticipantJoinedAsync(channelId, userId);
                break;

            case "participant_left":
                await _realtimeNotifier.VoiceParticipantLeftAsync(channelId, userId);
                break;
        }

        return true;
    }

    /// <summary>
    /// A voice token stays valid after its owner is removed from the server, so access is checked again
    /// when they join.
    /// </summary>
    private async Task<Channel?> GetConnectableChannelAsync(Guid userId, Guid channelId)
    {
        try
        {
            return await _channelsService.AssertChannelPermissionAsync(userId, channelId, ServerPermission.Connect);
        }
        catch (Exception ex) when (ex is ForbiddenException or ChannelNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Does what the SDK's WebhookReceiver does, except that fields the SDK does not know yet are
    /// skipped. WebhookReceiver rejects them, so a newer LiveKit server makes it refuse every
    /// participant event.
    /// </summary>
    private WebhookEvent VerifyAndParseWebhook(byte[] rawBody, string authHeader)
    {
        var claims = new TokenVerifier(_liveKitSettings.ApiKey, _liveKitSettings.ApiSecret).Verify(authHeader);

        var expectedHash = Convert.FromBase64String(claims.Sha256 ?? string.Empty);

        if (!CryptographicOperations.FixedTimeEquals(expectedHash, SHA256.HashData(rawBody)))
            throw new UnauthorizedAccessException();

        return WebhookParser.Parse<WebhookEvent>(Encoding.UTF8.GetString(rawBody));
    }

    private async Task<VoiceTokenResponse> MintTokenAsync(Guid userId, string room, bool canPublish = true)
    {
        var user = await _context.Users.FirstOrDefaultAsync(user => user.Id == userId);

        if (user is null)
            throw new UserNotFoundException(userId);

        var displayName = GetDisplayName(user);

        var token = new AccessToken(_liveKitSettings.ApiKey, _liveKitSettings.ApiSecret)
            .WithIdentity(userId.ToString())
            .WithName(displayName)
            .WithTtl(JoinTokenLifetime)
            .WithGrants(new VideoGrants
            {
                RoomJoin = true,
                Room = room,
                CanPublish = canPublish,
                CanSubscribe = true
            });

        return new VoiceTokenResponse
        {
            Token = token.ToJwt(),
            Url = _liveKitSettings.Url
        };
    }

    private async Task<List<VoiceParticipantSummary>> ListParticipantsAsync(string room)
    {
        try
        {
            var response = await _roomServiceClient.ListParticipants(new ListParticipantsRequest { Room = room });

            return response.Participants.Select(participant => participant.MapToSummary()).ToList();
        }
        catch (global::Twirp.Exception ex) when (ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
    }

    private static string GetDisplayName(User user) =>
        string.IsNullOrWhiteSpace(user.Username) ? $"{user.Name} {user.Surname}".Trim() : user.Username;
}
