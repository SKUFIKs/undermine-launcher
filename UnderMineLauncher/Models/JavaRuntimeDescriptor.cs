using System.Text.Json.Serialization;

namespace UnderMine.Models;

/// <summary>
/// Java runtime metadata returned by <c>/api/v1.0/java/{major}</c>. The launcher uses the
/// checksum and size to verify the downloaded archive before extracting it.
/// </summary>
public sealed class JavaRuntimeDescriptor
{
    [JsonPropertyName("major")]
    public int Major { get; set; }

    [JsonPropertyName("os")]
    public string Os { get; set; } = string.Empty;

    [JsonPropertyName("arch")]
    public string Arch { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = string.Empty;
}
