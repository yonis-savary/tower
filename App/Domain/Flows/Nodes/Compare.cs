using System.Text.Json.Nodes;
using App.Domain.AccessKeys;

namespace App.Domain.Flows.Nodes;

// Values compare as text, except `greater` and `less` between two numbers; `matches` takes `b` as a pattern with * and ?
public sealed class Compare : FlowFunction
{
    static readonly IReadOnlyList<string> Operators = ["equals", "not_equals", "contains", "starts_with", "ends_with", "matches", "greater", "less"];

    public override string Type => "value.compare";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Json("a"), FlowPin.Choice("operator", Operators), FlowPin.Json("b")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Boolean("result")];

    public override async Task Evaluate(FlowStep step)
    {
        var (a, b) = (await step.Value("a"), await step.Value("b"));
        var (left, right) = (FlowValues.Text(a), FlowValues.Text(b));

        var result = await step.Text("operator") switch
        {
            "not_equals" => left != right,
            "contains" => left.Contains(right, StringComparison.Ordinal),
            "starts_with" => left.StartsWith(right, StringComparison.Ordinal),
            "ends_with" => left.EndsWith(right, StringComparison.Ordinal),
            "matches" => AccessKeyService.Matches(right, left),
            "greater" => Order(a, b, left, right) > 0,
            "less" => Order(a, b, left, right) < 0,
            _ => left == right,
        };

        step.Output("result", JsonValue.Create(result));
    }

    static int Order(JsonNode? a, JsonNode? b, string left, string right) =>
        FlowValues.Number(a) is { } x && FlowValues.Number(b) is { } y ? x.CompareTo(y) : string.CompareOrdinal(left, right);
}
