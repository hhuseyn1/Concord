using Concord.Application.Enums;
using Concord.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Concord.Infrastructure.Services;

public class PresenceVisibilityService(ApplicationDbContext context)
{
    private readonly ApplicationDbContext _context = context;

    public async Task<HashSet<Guid>> GetViewableUserIdsAsync(Guid viewerId, IReadOnlyCollection<Guid> candidateUserIds)
    {
        if (candidateUserIds.Count == 0)
            return [];

        var viewableIds = await _context.Users
            .Where(user => candidateUserIds.Contains(user.Id))
            .Where(user => user.Id == viewerId ||
                (user.ActivityVisibility != ActivityVisibility.Nobody &&
                 !_context.Blocks.Any(block =>
                     (block.BlockerId == viewerId && block.BlockedId == user.Id) ||
                     (block.BlockerId == user.Id && block.BlockedId == viewerId)) &&
                 (_context.FriendRequests.Any(request =>
                      request.Status == FriendRequestStatus.Accepted &&
                      ((request.RequesterId == viewerId && request.AddresseeId == user.Id) ||
                       (request.RequesterId == user.Id && request.AddresseeId == viewerId))) ||
                  (user.ActivityVisibility == ActivityVisibility.Everyone &&
                   _context.ServerMembers.Any(member =>
                       member.UserId == user.Id &&
                       _context.ServerMembers.Any(viewer => viewer.UserId == viewerId && viewer.ServerId == member.ServerId))))))
            .Select(user => user.Id)
            .ToListAsync();

        return viewableIds.ToHashSet();
    }

    public async Task<List<Guid>> GetAudienceAsync(Guid userId)
    {
        var visibility = await _context.Users
            .Where(user => user.Id == userId)
            .Select(user => user.ActivityVisibility)
            .FirstOrDefaultAsync();

        if (visibility == ActivityVisibility.Nobody)
            return [];

        var audience = await _context.FriendRequests
            .Where(request => request.Status == FriendRequestStatus.Accepted &&
                              (request.RequesterId == userId || request.AddresseeId == userId))
            .Select(request => request.RequesterId == userId ? request.AddresseeId : request.RequesterId)
            .ToListAsync();

        if (visibility == ActivityVisibility.Everyone)
        {
            var serverIds = _context.ServerMembers
                .Where(member => member.UserId == userId)
                .Select(member => member.ServerId);

            audience.AddRange(await _context.ServerMembers
                .Where(member => serverIds.Contains(member.ServerId) && member.UserId != userId)
                .Select(member => member.UserId)
                .Distinct()
                .ToListAsync());
        }

        var blockedIds = await _context.Blocks
            .Where(block => block.BlockerId == userId || block.BlockedId == userId)
            .Select(block => block.BlockerId == userId ? block.BlockedId : block.BlockerId)
            .ToListAsync();

        return audience.Except(blockedIds).ToList();
    }
}
