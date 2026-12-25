using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Concord.Infrastructure.Services.Storage;

public record AzureBlobContainers(BlobContainerClient Public, BlobContainerClient Private);

public class AzureBlobFileStorage(AzureBlobContainers containers) : IFileStorage
{
    private readonly BlobContainerClient _containerClient = containers.Public;
    private readonly BlobContainerClient _privateContainerClient = containers.Private;

    public async Task<string> SaveAsync(Stream content, string purposeSegment, string fileName, string contentType)
    {
        var blobClient = _containerClient.GetBlobClient($"{purposeSegment}/{fileName}");

        await blobClient.UploadAsync(content, new BlobHttpHeaders { ContentType = contentType });

        return blobClient.Uri.ToString();
    }

    public async Task<string> SavePrivateAsync(Stream content, string fileName, string contentType)
    {
        await _privateContainerClient.GetBlobClient(fileName).UploadAsync(content, new BlobHttpHeaders { ContentType = contentType });

        return PrivateFileUrl.Create(fileName);
    }

    public async Task<Stream?> OpenPrivateAsync(string url)
    {
        if (!PrivateFileUrl.TryGetFileName(url, out var fileName))
            return null;

        try
        {
            return await _privateContainerClient.GetBlobClient(fileName).OpenReadAsync();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public bool OwnsUrl(string? url) => PrivateFileUrl.TryGetFileName(url, out _) || IsPublicUrl(url);

    private bool IsPublicUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith(_containerClient.Uri.ToString(), StringComparison.OrdinalIgnoreCase);

    public async Task DeleteAsync(string url)
    {
        BlobClient blob;

        if (PrivateFileUrl.TryGetFileName(url, out var privateFileName))
            blob = _privateContainerClient.GetBlobClient(privateFileName);
        else if (IsPublicUrl(url))
            blob = _containerClient.GetBlobClient(url[(_containerClient.Uri.ToString().Length + 1)..]);
        else
            return;

        try
        {
            await blob.DeleteIfExistsAsync();
        }
        catch
        {
        }
    }
}
