using System.Security.Cryptography;
using Concord.Application.Models;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Context;
using Concord.Infrastructure.Services.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Concord.Infrastructure.Services;

public class AttachmentsService(
    ApplicationDbContext context,
    ChannelsService channelsService,
    DirectMessagesService directMessagesService,
    IFileStorage fileStorage,
    IDataProtectionProvider dataProtectionProvider)
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

    private readonly ApplicationDbContext _context = context;
    private readonly ChannelsService _channelsService = channelsService;
    private readonly DirectMessagesService _directMessagesService = directMessagesService;
    private readonly IFileStorage _fileStorage = fileStorage;
    private readonly ITimeLimitedDataProtector _protector =
        dataProtectionProvider.CreateProtector("Concord.AttachmentLink").ToTimeLimitedDataProtector();

    /// <summary>
    /// Creates a link that opens the message's attachment without signing in, for a caller who can read the message.
    /// </summary>
    public async Task<AttachmentLinkResponse> CreateLinkAsync(Guid currentUserId, Guid messageId)
    {
        var url = await GetReadableAttachmentUrlAsync(currentUserId, messageId);

        if (url is null)
            throw new AttachmentNotFoundException();

        await using (var stream = await _fileStorage.OpenPrivateAsync(url))
        {
            if (stream is null)
                throw new AttachmentNotFoundException();
        }

        return new AttachmentLinkResponse
        {
            Url = $"/Api/V1.0/Files/Attachment/Content/{_protector.Protect(url, LinkLifetime)}",
            ExpiresInSeconds = (int)LinkLifetime.TotalSeconds
        };
    }

    public async Task<(Stream Content, string FileName, string ContentType)> OpenAsync(string token)
    {
        string url;

        try
        {
            url = _protector.Unprotect(token);
        }
        catch (CryptographicException)
        {
            throw new AttachmentNotFoundException();
        }

        if (!PrivateFileUrl.TryGetFileName(url, out var fileName) ||
            await _fileStorage.OpenPrivateAsync(url) is not { } content)
            throw new AttachmentNotFoundException();

        return (content, fileName, FilesService.GetContentType(fileName));
    }

    private async Task<string?> GetReadableAttachmentUrlAsync(Guid currentUserId, Guid messageId)
    {
        var message = await _context.Messages
            .Where(entry => entry.Id == messageId)
            .Select(entry => new { entry.ChannelId, entry.AttachmentUrl })
            .FirstOrDefaultAsync();

        if (message is not null)
        {
            await _channelsService.AssertChannelMemberAsync(currentUserId, message.ChannelId);
            return message.AttachmentUrl;
        }

        var directMessage = await _context.DirectMessages
            .Where(entry => entry.Id == messageId)
            .Select(entry => new { entry.ConversationId, entry.AttachmentUrl })
            .FirstOrDefaultAsync();

        if (directMessage is null)
            throw new AttachmentNotFoundException();

        await _directMessagesService.AssertConversationAccessAsync(currentUserId, directMessage.ConversationId);
        return directMessage.AttachmentUrl;
    }
}
