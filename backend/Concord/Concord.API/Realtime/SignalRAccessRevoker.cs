using System.Text.Json;
using Concord.API.Hubs;
using Concord.Application.Realtime;
using Concord.Infrastructure.Context;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace Concord.API.Realtime;

/// <summary>
/// Applies a revocation to this instance's connections, then publishes it over Redis so every other
/// API instance does the same. Applying one twice is harmless.
/// </summary>
public class SignalRAccessRevoker(
    HubConnectionTracker tracker,
    IHubContext<MessagesHub> messagesHubContext,
    IHubContext<VoiceHub> voiceHubContext,
    IHubContext<ServersHub> serversHubContext,
    IServiceProvider serviceProvider,
    IServiceScopeFactory scopeFactory,
    ILogger<SignalRAccessRevoker> logger) : BackgroundService, IRealtimeAccessRevoker
{
    private static readonly RedisChannel RevocationChannel = RedisChannel.Literal("Concord:RealtimeAccessRevoked");

    private static readonly TimeSpan SubscribeRetryDelay = TimeSpan.FromSeconds(5);

    private readonly HubConnectionTracker _tracker = tracker;
    private readonly IHubContext<MessagesHub> _messagesHubContext = messagesHubContext;
    private readonly IHubContext<VoiceHub> _voiceHubContext = voiceHubContext;
    private readonly IHubContext<ServersHub> _serversHubContext = serversHubContext;
    private readonly IServiceProvider _serviceProvider = serviceProvider;
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
    private readonly ILogger<SignalRAccessRevoker> _logger = logger;

    // Resolved on use, because creating the connection throws while Redis is down and that must not
    // stop the API from starting.
    private ISubscriber Subscriber => _serviceProvider.GetRequiredService<IConnectionMultiplexer>().GetSubscriber();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var messages = await Subscriber.SubscribeAsync(RevocationChannel);
                messages.OnMessage(message => HandleMessageAsync(message.Message));
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not subscribe to realtime revocations; retrying in {Delay}", SubscribeRetryDelay);
                await Task.Delay(SubscribeRetryDelay, stoppingToken);
            }
        }
    }

    public async Task RevokeServerAccessAsync(Guid userId, Guid serverId)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var channelIds = await context.Channels
            .Where(channel => channel.ServerId == serverId)
            .Select(channel => channel.Id)
            .ToListAsync();

        await ApplyAndPublishAsync(new Revocation(userId, serverId, channelIds));
    }

    public Task DisconnectRevokedSessionsAsync(Guid userId) => ApplyAndPublishAsync(new Revocation(userId, null, []));

    private async Task ApplyAndPublishAsync(Revocation revocation)
    {
        await ApplyAsync(revocation);

        try
        {
            await Subscriber.PublishAsync(RevocationChannel, JsonSerializer.Serialize(revocation));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not publish realtime revocation for user {UserId}; other API instances may keep their connections", revocation.UserId);
        }
    }

    private async Task HandleMessageAsync(RedisValue payload)
    {
        try
        {
            if (JsonSerializer.Deserialize<Revocation>(payload.ToString()) is { } revocation)
                await ApplyAsync(revocation);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not apply a realtime revocation received from Redis");
        }
    }

    private async Task ApplyAsync(Revocation revocation)
    {
        var connections = _tracker.GetConnections(revocation.UserId);

        if (connections.Count == 0)
            return;

        if (revocation.ServerId is not { } serverId)
        {
            await CloseRevokedSessionsAsync(revocation.UserId, connections);
            return;
        }

        foreach (var connection in connections)
        {
            var connectionId = connection.Context.ConnectionId;

            if (connection.HubType == typeof(ServersHub))
                await _serversHubContext.Groups.RemoveFromGroupAsync(connectionId, $"Server:{serverId}");
            else if (connection.HubType == typeof(MessagesHub))
                await LeaveChannelsAsync(_messagesHubContext.Groups, connectionId, revocation.ChannelIds);
            else if (connection.HubType == typeof(VoiceHub))
                await LeaveChannelsAsync(_voiceHubContext.Groups, connectionId, revocation.ChannelIds);
        }
    }

    private async Task CloseRevokedSessionsAsync(Guid userId, List<HubConnectionTracker.TrackedConnection> connections)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var liveSessionIds = await context.Sessions
            .Where(session => session.UserId == userId)
            .Select(session => session.Id)
            .ToListAsync();

        foreach (var connection in connections)
        {
            if (connection.SessionId is not { } sessionId || !liveSessionIds.Contains(sessionId))
                connection.Context.Abort();
        }
    }

    private static async Task LeaveChannelsAsync(IGroupManager groups, string connectionId, List<Guid> channelIds)
    {
        foreach (var channelId in channelIds)
            await groups.RemoveFromGroupAsync(connectionId, $"Channel:{channelId}");
    }

    public record Revocation(Guid UserId, Guid? ServerId, List<Guid> ChannelIds);
}
