using Concord.Application.Models;
using Concord.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Concord.API.Controllers;


[Route("Api/V1.0/Files")]
[Authorize]
public class FilesController(FilesService filesService, AttachmentsService attachmentsService) : BaseApiController
{
    private readonly FilesService _filesService = filesService;
    private readonly AttachmentsService _attachmentsService = attachmentsService;

    [HttpPost("Avatar")]
    public async Task<FileUploadResponse> UploadAvatarAsync(IFormFile file)
    {
        return await _filesService.UploadAvatarAsync(GetUserId(), file);
    }

    [HttpPost("ServerIcon")]
    public async Task<FileUploadResponse> UploadServerIconAsync(IFormFile file)
    {
        return await _filesService.UploadServerIconAsync(GetUserId(), file);
    }

    [HttpPost("Attachment")]
    public async Task<FileUploadResponse> UploadAttachmentAsync(IFormFile file)
    {
        return await _filesService.UploadAttachmentAsync(GetUserId(), file);
    }

    [HttpGet("Attachment/{messageId:guid}/Link")]
    public async Task<AttachmentLinkResponse> GetAttachmentLinkAsync(Guid messageId)
    {
        return await _attachmentsService.CreateLinkAsync(GetUserId(), messageId);
    }

    // The token in the link is the permission, because browsers cannot send an access token for images or downloads.
    [HttpGet("Attachment/Content/{token}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetAttachmentContentAsync(string token)
    {
        var (content, fileName, contentType) = await _attachmentsService.OpenAsync(token);

        var opensInBrowser = contentType == "application/pdf" ||
            contentType.StartsWith("image/") || contentType.StartsWith("video/") || contentType.StartsWith("audio/");

        Response.Headers.CacheControl = "private, max-age=600";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.ContentDisposition = $"{(opensInBrowser ? "inline" : "attachment")}; filename=\"{fileName}\"";

        return File(content, contentType, enableRangeProcessing: true);
    }
}
