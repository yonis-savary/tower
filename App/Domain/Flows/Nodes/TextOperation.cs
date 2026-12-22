using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace App.Domain.Flows.Nodes;

// `extract` gives the first group of the pattern `argument`, or the whole match without a group, null without a match;
// `split` cuts at `argument` and gives a list
public sealed class TextOperation : FlowFunction
{
    // A pattern written by the user must not hold a run: one that backtracks too long fails the node
    static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    static readonly IReadOnlyList<string> Operators =
        ["lower", "upper", "trim", "length", "replace", "extract", "split"];

    public override string Type => "value.string";

    public override IReadOnlyList<FlowPin> Inputs =>
    [
        FlowPin.Text("text"), FlowPin.Choice("operator", Operators), FlowPin.Text("argument"),
        FlowPin.Text("replacement")
    ];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("result")];


    public override async Task Evaluate(FlowStep step)
    {
        var (text, argument) = (await step.Text("text"), await step.Text("argument"));

        JsonNode? result = await step.Text("operator") switch
        {
            "upper" => JsonValue.Create(text.ToUpperInvariant()),
            "trim" => JsonValue.Create(text.Trim()),
            "length" => JsonValue.Create(text.Length),
            "replace" => JsonValue.Create(
                argument == ""
                    ? text
                    : text.Replace(argument, await step.Text("replacement"), StringComparison.Ordinal)),
            "extract" => Extract(text, argument),
            "split" => new JsonArray(
                [.. text.Split(argument == "" ? "," : argument).Select(part => (JsonNode?)JsonValue.Create(part))]),
            _ => JsonValue.Create(text.ToLowerInvariant()),
        };

        step.Output("result", result);
    }


    public override string Describe(FlowStep step)
    {
        var @operator = step.ReadText("operator");
        IReadOnlyList<string> pins = @operator switch
        {
            "replace" => ["text", "argument", "replacement"],
            "extract" or "split" => ["text", "argument"],
            _ => ["text"],
        };
        return $"{@operator}({string.Join(", ", pins.Select(step.ShownInput))}) → {step.ShownOutput("result")}";
    }


    static JsonNode? Extract(string text, string pattern)
    {
        try
        {
            var match = Regex.Match(text, pattern, RegexOptions.None, PatternTimeout);
            if (!match.Success)
                return null;

            return JsonValue.Create(match.Groups.Count > 1 ? match.Groups[1].Value : match.Value);
        }
        catch (ArgumentException invalid)
        {
            throw new FlowNodeFailure($"argument must be a regular expression, got {pattern}: {invalid.Message}");
        }
        catch (RegexMatchTimeoutException)
        {
            throw new FlowNodeFailure($"the pattern {pattern} took longer than {PatternTimeout.TotalMilliseconds} ms");
        }
    }
}
