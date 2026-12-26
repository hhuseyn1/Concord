namespace Concord.Infrastructure.Services.Storage;

public interface IFileStorage
{
    Task<string> SaveAsync(Stream content, string purposeSegment, string fileName, string contentType);

    /// <summary>
    /// Saves a file with no public address. The returned value only identifies it; read it with <see cref="OpenPrivateAsync"/>.
    /// </summary>
    Task<string> SavePrivateAsync(Stream content, string fileName, string contentType);

    /// <summary>Opens a private file as a seekable stream, or returns null if it does not exist.</summary>
    Task<Stream?> OpenPrivateAsync(string url);

    bool OwnsUrl(string? url);

    Task DeleteAsync(string url);
}
