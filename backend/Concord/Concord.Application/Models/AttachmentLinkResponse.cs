using System.Text.Json.Serialization;

namespace Concord.Application.Models;

public class AttachmentLinkResponse
{
    [JsonPropertyName("Url")]
    public string Url { get; set; } = null!;

    [JsonPropertyName("ExpiresInSeconds")]
    public int ExpiresInSeconds { get; set; }
}
