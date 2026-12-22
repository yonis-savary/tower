using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Domain.Diagrams;

public abstract record DiagramField(string Name, bool Required = false)
{
    public abstract string? ProblemOf(JsonNode value, string path);


    public abstract Dictionary<string, object?> Describe();


    protected Dictionary<string, object?> Described(string kind, params (string Key, object? Value)[] extras)
    {
        var description = new Dictionary<string, object?>();
        if (Name != "")
            description["name"] = Name;
        description["kind"] = kind;
        description["required"] = Required;
        foreach (var (key, value) in extras)
            description[key] = value;

        return description;
    }


    protected static string KindOf(JsonNode value) =>
        value.GetValueKind() switch
        {
            JsonValueKind.String => "a string",
            JsonValueKind.Number => "a number",
            JsonValueKind.True or JsonValueKind.False => "a boolean",
            JsonValueKind.Array => "a list",
            JsonValueKind.Object => "an object",
            _ => "null",
        };
}

public sealed record DiagramText(string Name, int MaxLength, bool Required = false) : DiagramField(Name, Required)
{
    public override string? ProblemOf(JsonNode value, string path)
    {
        var expected = $"{path} must be a string of {(Required ? 1 : 0)} to {MaxLength} characters";
        if (value.GetValueKind() != JsonValueKind.String)
            return $"{expected}, got {KindOf(value)}";

        var length = value.GetValue<string>().Length;
        return length > MaxLength || (Required && length == 0) ? $"{expected}, got {length}" : null;
    }


    public override Dictionary<string, object?> Describe() => Described("text", ("max_length", MaxLength));
}

public sealed record DiagramFlag(string Name) : DiagramField(Name)
{
    public override string? ProblemOf(JsonNode value, string path) =>
        value.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? null
            : $"{path} must be a boolean, got {KindOf(value)}";


    public override Dictionary<string, object?> Describe() => Described("boolean");
}

public sealed record DiagramChoice(string Name, IReadOnlyList<string> Options, bool Required = false)
    : DiagramField(Name, Required)
{
    public override string? ProblemOf(JsonNode value, string path) =>
        value.GetValueKind() == JsonValueKind.String && Options.Contains(value.GetValue<string>())
            ? null
            : $"{path} must be one of {string.Join(", ", Options)}, got {(value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : KindOf(value))}";


    public override Dictionary<string, object?> Describe() => Described("choice", ("options", Options));
}

public sealed record DiagramNumber(string Name, bool Required = false) : DiagramField(Name, Required)
{
    public override string? ProblemOf(JsonNode value, string path) =>
        value.GetValueKind() == JsonValueKind.Number && double.IsFinite(value.GetValue<double>())
            ? null
            : $"{path} must be a number, got {KindOf(value)}";


    public override Dictionary<string, object?> Describe() => Described("number");
}

public sealed record DiagramList(string Name, int MaxItems, DiagramField Item) : DiagramField(Name)
{
    public override string? ProblemOf(JsonNode value, string path)
    {
        if (value is not JsonArray items)
            return $"{path} must be a list, got {KindOf(value)}";
        if (items.Count > MaxItems)
            return $"{path} holds {MaxItems} items at most, got {items.Count}";

        return items
            .Select((item, index) =>
                item is null ? $"{path}.{index} must not be null" : Item.ProblemOf(item, $"{path}.{index}"))
            .FirstOrDefault(problem => problem is not null);
    }


    public override Dictionary<string, object?> Describe() =>
        Described(
            "list",
            ("max_items", MaxItems),
            ("item", Item.Describe()));
}

// An object with known keys only: an unknown key is refused, so that a misspelt field never goes unnoticed
public sealed record DiagramShape(string Name, IReadOnlyList<DiagramField> Fields) : DiagramField(Name)
{
    public DiagramShape(params DiagramField[] fields) : this("", fields)
    {
    }


    public DiagramShape With(params DiagramField[] fields) => this with { Fields = [.. Fields, .. fields] };


    public override string? ProblemOf(JsonNode value, string path)
    {
        if (value is not JsonObject values)
            return $"{path} must be an object, got {KindOf(value)}";

        var prefix = path == "" ? "" : $"{path}.";
        if (values.Select(entry => entry.Key).FirstOrDefault(key => Fields.All(field => field.Name != key)) is
            { } unknown)
            return
                $"{prefix}{unknown} is not a known field, expected one of {string.Join(", ", Fields.Select(field => field.Name))}";
        if (Fields.FirstOrDefault(field => field.Required && values[field.Name] is null) is { } missing)
            return $"{prefix}{missing.Name} is required";

        return Fields
            .Where(field => values[field.Name] is not null)
            .Select(field => field.ProblemOf(values[field.Name]!, $"{prefix}{field.Name}"))
            .FirstOrDefault(problem => problem is not null);
    }


    public override Dictionary<string, object?> Describe() =>
        Described(
            "object",
            ("fields", Fields.Select(field => field.Describe()).ToList()));
}
