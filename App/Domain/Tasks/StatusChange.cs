using System.Text.Json.Serialization;

namespace App.Domain.Tasks;

public sealed record StatusChange(
    [property: JsonPropertyName("at")] DateTime At,
    [property: JsonPropertyName("from")] string? From,
    [property: JsonPropertyName("to")] string? To,
    [property: JsonPropertyName("from_category")]
    string FromCategory,
    [property: JsonPropertyName("to_category")]
    string ToCategory);
