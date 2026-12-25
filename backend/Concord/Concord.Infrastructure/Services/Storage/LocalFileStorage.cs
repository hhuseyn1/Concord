using Microsoft.AspNetCore.Hosting;

namespace Concord.Infrastructure.Services.Storage;

public class LocalFileStorage(IWebHostEnvironment environment) : IFileStorage
{
    private const string UploadsUrlPrefix = "/uploads/";

    private readonly IWebHostEnvironment _environment = environment;

    // Outside the web root, so the static file middleware can never serve it.
    private string PrivateDirectory => Path.Combine(_environment.ContentRootPath, "private-uploads");

    public async Task<string> SaveAsync(Stream content, string purposeSegment, string fileName, string contentType)
    {
        var directoryPath = Path.Combine(_environment.WebRootPath, "uploads", purposeSegment);
        Directory.CreateDirectory(directoryPath);

        var fullPath = Path.Combine(directoryPath, fileName);

        await using (var stream = new FileStream(fullPath, FileMode.Create))
        {
            await content.CopyToAsync(stream);
        }

        return $"{UploadsUrlPrefix}{purposeSegment}/{fileName}";
    }

    public async Task<string> SavePrivateAsync(Stream content, string fileName, string contentType)
    {
        Directory.CreateDirectory(PrivateDirectory);

        await using (var stream = new FileStream(Path.Combine(PrivateDirectory, fileName), FileMode.CreateNew))
        {
            await content.CopyToAsync(stream);
        }

        return PrivateFileUrl.Create(fileName);
    }

    public Task<Stream?> OpenPrivateAsync(string url)
    {
        if (!PrivateFileUrl.TryGetFileName(url, out var fileName))
            return Task.FromResult<Stream?>(null);

        var fullPath = Path.Combine(PrivateDirectory, fileName);

        return Task.FromResult<Stream?>(File.Exists(fullPath)
            ? new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true)
            : null);
    }

    public bool OwnsUrl(string? url) =>
        PrivateFileUrl.TryGetFileName(url, out _) ||
        (!string.IsNullOrWhiteSpace(url) && url.StartsWith(UploadsUrlPrefix, StringComparison.Ordinal));

    public Task DeleteAsync(string url)
    {
        try
        {
            if (PrivateFileUrl.TryGetFileName(url, out var privateFileName))
            {
                File.Delete(Path.Combine(PrivateDirectory, privateFileName));
                return Task.CompletedTask;
            }

            var relativePath = url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var uploadsRoot = Path.GetFullPath(Path.Combine(_environment.WebRootPath, "uploads")) + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(Path.Combine(_environment.WebRootPath, relativePath));

            if (fullPath.StartsWith(uploadsRoot, StringComparison.Ordinal) && File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch
        {
        }

        return Task.CompletedTask;
    }
}
