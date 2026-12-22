using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

// Down splits a result into an expected and an actual block again, but loses the "to challenge" flag: they had no place for it
public sealed partial class M2026_12_18_100000_MergeDiagramResults : Migration
{
    const int MaxLabelLength = 200;
    const int MaxTextLength = 2000;
    const string NoLabel = "—";

    static readonly string[] Tables = ["diagram", "diagram_version"];

    public override void Up(Plan plan, Database database) => Rewrite(database, Merge);

    public override void Down(Plan plan, Database database) => Rewrite(database, Split);

    static void Rewrite(Database database, Func<string, string> rewrite)
    {
        foreach (var table in Tables)
        foreach (var row in database.Query($"SELECT id, content FROM {table}"))
            database.Exec($"UPDATE {table} SET content = {{}} WHERE id = {{}}", rewrite((string)row["content"]!), row["id"]);
    }

    public static string Merge(string content)
    {
        var document = JsonNode.Parse(content)!.AsObject();
        var nodes = document["nodes"]!.AsArray();
        var edges = document["edges"]!.AsArray();
        var layout = document["layout"]?.AsObject();
        var byId = nodes.OfType<JsonObject>().ToDictionary(node => (string)node["id"]!);

        var pairs = edges.OfType<JsonObject>()
            .Where(edge => TypeOf(byId, edge["from"]) == "expected" && TypeOf(byId, edge["to"]) == "actual")
            .GroupBy(edge => (string)edge["to"]!)
            .Select(group => group.First())
            .GroupBy(edge => (string)edge["from"]!)
            .Select(group => group.First())
            .ToList();

        var mergedInto = new Dictionary<string, string>();
        foreach (var pair in pairs)
        {
            var expected = byId[(string)pair["from"]!];
            var actual = byId[(string)pair["to"]!];
            mergedInto[(string)actual["id"]!] = (string)expected["id"]!;
            byId[(string)expected["id"]!] = Result(expected, actual);
            byId.Remove((string)actual["id"]!);
            edges.Remove(pair);
            layout?.Remove((string)actual["id"]!);
        }

        foreach (var (id, node) in byId.ToList())
        {
            if ((string?)node["type"] == "expected")
                byId[id] = Result(node, null);
            else if ((string?)node["type"] == "actual")
                byId[id] = Result(null, node);
        }

        foreach (var edge in edges.OfType<JsonObject>())
        {
            if (mergedInto.TryGetValue((string)edge["from"]!, out var from))
                edge["from"] = from;
            if (mergedInto.TryGetValue((string)edge["to"]!, out var to))
                edge["to"] = to;
        }

        document["nodes"] = new JsonArray([.. nodes.OfType<JsonObject>()
            .Select(node => (string)node["id"]!)
            .Where(byId.ContainsKey)
            .Select(id => (JsonNode)byId[id].DeepClone())]);
        return document.ToJsonString();
    }

    // Diagrams drawn by the QA skill wrote the verdict as an icon in the label: a match leaves the actual result empty, a
    // question marks the block to challenge
    static JsonObject Result(JsonObject? expected, JsonObject? actual)
    {
        var id = (string)(expected ?? actual)!["id"]!;
        var expectedText = ExpectedPrefix().Replace(Label(expected), "");
        var actualText = Label(actual);
        var challenge = expectedText.Equals("À valider", StringComparison.OrdinalIgnoreCase) || actualText.StartsWith('❓');

        if (expectedText.Equals("À valider", StringComparison.OrdinalIgnoreCase))
            expectedText = "";
        if (actualText.StartsWith('✅'))
            actualText = "";
        actualText = VerdictIcon().Replace(actualText, "");

        var result = new JsonObject { ["id"] = id, ["type"] = "result" };
        if (expectedText != "")
            result["expected"] = Truncated(expectedText, MaxTextLength);
        if (actualText != "")
            result["actual"] = Truncated(actualText, MaxTextLength);
        if (challenge)
            result["challenge"] = true;

        var description = string.Join("\n\n", new[] { expected, actual }.Select(Description).Where(text => text != ""));
        if (description != "")
            result["description"] = Truncated(description, MaxTextLength);
        return result;
    }

    public static string Split(string content)
    {
        var document = JsonNode.Parse(content)!.AsObject();
        var nodes = document["nodes"]!.AsArray();
        var edges = document["edges"]!.AsArray();
        var ids = nodes.OfType<JsonObject>()
            .Select(node => (string)node["id"]!)
            .ToHashSet();
        var split = new JsonArray();

        foreach (var node in nodes.OfType<JsonObject>())
        {
            if ((string?)node["type"] != "result")
            {
                split.Add(node.DeepClone());
                continue;
            }

            var id = (string)node["id"]!;
            var actualId = $"{id}-actual";
            for (var index = 2; ids.Contains(actualId); index++)
                actualId = $"{id}-actual-{index}";
            ids.Add(actualId);

            var expected = new JsonObject { ["id"] = id, ["type"] = "expected", ["label"] = Truncated(Text(node["expected"]) is { Length: > 0 } text ? text : NoLabel, MaxLabelLength) };
            if (Text(node["description"]) is { Length: > 0 } description)
                expected["description"] = description;
            split.Add(expected);
            split.Add(new JsonObject { ["id"] = actualId, ["type"] = "actual", ["label"] = Truncated(Text(node["actual"]) is { Length: > 0 } actual ? actual : NoLabel, MaxLabelLength) });

            foreach (var edge in edges.OfType<JsonObject>().Where(edge => (string)edge["from"]! == id))
                edge["from"] = actualId;
            edges.Add(new JsonObject { ["from"] = id, ["to"] = actualId, ["type"] = "arrow" });
        }

        document["nodes"] = split;
        return document.ToJsonString();
    }

    static string? TypeOf(Dictionary<string, JsonObject> byId, JsonNode? id) =>
        id is not null && byId.TryGetValue((string)id!, out var node) ? (string?)node["type"] : null;

    static string Label(JsonObject? node) => Text(node?["label"]).Trim();

    static string Description(JsonObject? node) => Text(node?["description"]).Trim();

    static string Text(JsonNode? value) => value is JsonValue text && text.TryGetValue<string>(out var found) ? found : "";

    static string Truncated(string text, int length) => text.Length <= length ? text : text[..length];

    [GeneratedRegex(@"^Attendu\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ExpectedPrefix();

    [GeneratedRegex(@"^(✅|❌|❓)\s*")]
    private static partial Regex VerdictIcon();
}
