using Concord.Application.Enums;
using Concord.Domain.Entities;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace Concord.Infrastructure.Services;

public record PresenceChange(PresenceStatus Status, DateTime? LastSeenAt);

public class PresenceService(ApplicationDbContext context, IDatabase redisDatabase)
{
    private readonly ApplicationDbContext _context = context;
    private readonly IDatabase _redisDatabase = redisDatabase;

    private static readonly TimeSpan ConnectionCountTtl = TimeSpan.FromMinutes(3);

    public async Task<PresenceChange?> HandleConnectAsync(Guid userId)
    {
        var key = GetConnectionCountKey(userId);
        var connectionCount = await _redisDatabase.StringIncrementAsync(key);
        await _redisDatabase.KeyExpireAsync(key, ConnectionCountTtl);

        if (connectionCount != 1)
            return null;

        var presence = await GetOrCreatePresenceAsync(userId);

        if (presence.Status == PresenceStatus.Invisible)
            return null;

        if (presence.Status == PresenceStatus.Offline)
            presence.Status = PresenceStatus.Online;

        await _context.SaveChangesAsync();

        return new PresenceChange(presence.Status, null);
    }

    public async Task<PresenceChange?> HandleDisconnectAsync(Guid userId)
    {
        var key = GetConnectionCountKey(userId);
        var connectionCount = await _redisDatabase.StringDecrementAsync(key);

        if (connectionCount <= 0)
            await _redisDatabase.KeyDeleteAsync(key);
        else
            await _redisDatabase.KeyExpireAsync(key, ConnectionCountTtl);

        if (connectionCount != 0)
            return null;

        var presence = await GetOrCreatePresenceAsync(userId);

        // An invisible user already looks offline: stay invisible for the next connection and change nothing others can see.
        if (presence.Status == PresenceStatus.Invisible)
            return null;

        presence.Status = PresenceStatus.Offline;
        presence.LastSeenAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return new PresenceChange(PresenceStatus.Offline, presence.LastSeenAt);
    }

    public Task RenewConnectionAsync(Guid userId) =>
        _redisDatabase.KeyExpireAsync(GetConnectionCountKey(userId), ConnectionCountTtl);

    public async Task<PresenceChange?> SetStatusAsync(Guid userId, PresenceStatus status)
    {
        if (status == PresenceStatus.Offline)
            throw new ParameterValidationException(nameof(status));

        var presence = await GetOrCreatePresenceAsync(userId);
        var wasVisible = ToVisibleStatus(presence.Status) != PresenceStatus.Offline;
        presence.Status = status;

        // Going invisible must look the same as disconnecting.
        if (status == PresenceStatus.Invisible && wasVisible)
            presence.LastSeenAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        if (status != PresenceStatus.Invisible)
            return new PresenceChange(status, null);

        return wasVisible ? new PresenceChange(PresenceStatus.Offline, presence.LastSeenAt) : null;
    }

    public static PresenceStatus ToVisibleStatus(PresenceStatus status) =>
        status == PresenceStatus.Invisible ? PresenceStatus.Offline : status;

    private async Task<UserPresence> GetOrCreatePresenceAsync(Guid userId)
    {
        var presence = await _context.UserPresences
            .FirstOrDefaultAsync(presence => presence.UserId == userId);

        if (presence is null)
        {
            presence = new UserPresence { UserId = userId };
            _context.UserPresences.Add(presence);
        }

        return presence;
    }

    private static string GetConnectionCountKey(Guid userId) => $"presence:conn-count:{userId}";
}
