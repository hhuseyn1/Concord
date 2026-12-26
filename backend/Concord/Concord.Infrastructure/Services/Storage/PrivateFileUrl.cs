namespace Concord.Infrastructure.Services.Storage;

/// <summary>
/// Identifier stored for a private file, the same for every storage. It is not an address that can be opened.
/// </summary>
public static class PrivateFileUrl
{
    private const string Prefix = "/attachments/";

    public static string Create(string fileName) => Prefix + fileName;

    public static bool TryGetFileName(string? url, out string fileName)
    {
        fileName = string.Empty;

        if (url is null || !url.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        var name = url[Prefix.Length..];

        if (name.Length == 0 || name.Contains("..") || name.IndexOfAny(['/', '\\', ':']) >= 0)
            return false;

        fileName = name;
        return true;
    }
}
