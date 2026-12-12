using System.Text.Json.Serialization;

namespace PaperlessMCP.Models.Groups;

public record PaperlessGroup
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;
}
