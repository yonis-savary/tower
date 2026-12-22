using System.Text.Json.Nodes;
using App.Migrations;

namespace Tests.Migrations;

public sealed class MergeDiagramResultsTest
{
    const string Separate = """
                            {
                              "nodes": [
                                {"id": "paid", "type": "decision", "label": "Already paid?"},
                                {"id": "refused-expected", "type": "expected", "label": "Attendu : The invoice is refused", "description": "SCRUM-12, criterion 2"},
                                {"id": "refused-actual", "type": "actual", "label": "❌ The invoice is sent twice", "description": "Seen twice"},
                                {"id": "sent-expected", "type": "expected", "label": "Attendu : The invoice is sent"},
                                {"id": "sent-actual", "type": "actual", "label": "✅ The invoice is sent"},
                                {"id": "legacy-expected", "type": "expected", "label": "Attendu : À valider"},
                                {"id": "legacy-actual", "type": "actual", "label": "❓ No button on the legacy form"},
                                {"id": "alone", "type": "expected", "label": "A lone expected result"},
                                {"id": "next", "type": "step", "label": "Save the invoice"}
                              ],
                              "edges": [
                                {"from": "paid", "to": "refused-expected", "type": "arrow", "label": "yes"},
                                {"from": "refused-expected", "to": "refused-actual", "type": "arrow"},
                                {"from": "paid", "to": "sent-expected", "type": "arrow", "label": "no"},
                                {"from": "sent-expected", "to": "sent-actual", "type": "arrow"},
                                {"from": "sent-actual", "to": "next", "type": "arrow"},
                                {"from": "paid", "to": "legacy-expected", "type": "arrow"},
                                {"from": "legacy-expected", "to": "legacy-actual", "type": "arrow"}
                              ],
                              "layout": {"refused-expected": {"x": 0, "y": 0}, "refused-actual": {"x": 0, "y": 100}}
                            }
                            """;


    static JsonObject Node(JsonNode document, string id) =>
        document["nodes"]!.AsArray()
            .OfType<JsonObject>()
            .Single(node => (string)node["id"]! == id);


    [Fact]
    public void AnExpectedAndItsActualResultBecomeOneResult()
    {
        var merged = JsonNode.Parse(M2026_12_18_100000_MergeDiagramResults.Merge(Separate))!;

        var refused = Node(merged, "refused-expected");
        Assert.Equal("result", (string)refused["type"]!);
        Assert.Equal("The invoice is refused", (string)refused["expected"]!);
        Assert.Equal("The invoice is sent twice", (string)refused["actual"]!);
        Assert.Equal("SCRUM-12, criterion 2\n\nSeen twice", (string)refused["description"]!);
        Assert.Null(refused["label"]);

        Assert.DoesNotContain(merged["nodes"]!.AsArray(), node => ((string)node!["id"]!).EndsWith("-actual"));
        Assert.Equal(["refused-expected"], merged["layout"]!.AsObject().Select(position => position.Key));
    }


    [Fact]
    public void TheVerdictIconsOfTheQaSkillBecomeTheStateOfTheResult()
    {
        var merged = JsonNode.Parse(M2026_12_18_100000_MergeDiagramResults.Merge(Separate))!;

        Assert.Null(Node(merged, "sent-expected")["actual"]);
        var legacy = Node(merged, "legacy-expected");
        Assert.True((bool)legacy["challenge"]!);
        Assert.Null(legacy["expected"]);
        Assert.Equal("No button on the legacy form", (string)legacy["actual"]!);
        Assert.Equal("A lone expected result", (string)Node(merged, "alone")["expected"]!);
    }


    [Fact]
    public void TheLinksOfAMergedActualResultLeaveTheResult()
    {
        var merged = JsonNode.Parse(M2026_12_18_100000_MergeDiagramResults.Merge(Separate))!;

        var edges = merged["edges"]!.AsArray()
            .Select(edge => $"{edge!["from"]}>{edge["to"]}")
            .ToList();
        Assert.Equal(
            ["paid>refused-expected", "paid>sent-expected", "sent-expected>next", "paid>legacy-expected"],
            edges);
    }


    [Fact]
    public void DownSplitsAResultAgain()
    {
        var split = JsonNode.Parse(
            M2026_12_18_100000_MergeDiagramResults.Split(M2026_12_18_100000_MergeDiagramResults.Merge(Separate)))!;

        Assert.Equal("expected", (string)Node(split, "refused-expected")["type"]!);
        Assert.Equal("The invoice is sent twice", (string)Node(split, "refused-expected-actual")["label"]!);
        Assert.Equal("—", (string)Node(split, "sent-expected-actual")["label"]!);
        var edges = split["edges"]!.AsArray()
            .Select(edge => $"{edge!["from"]}>{edge["to"]}")
            .ToList();
        Assert.Contains("sent-expected-actual>next", edges);
        Assert.Contains("refused-expected>refused-expected-actual", edges);
    }
}
