using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

// `round` rounds `a` to `b` decimals
public sealed class MathOperation : FlowFunction
{
    static readonly IReadOnlyList<string> Operators =
        ["add", "subtract", "multiply", "divide", "modulo", "min", "max", "round"];

    static readonly IReadOnlyDictionary<string, string> Symbols = new Dictionary<string, string>
    {
        ["add"] = "+",
        ["subtract"] = "-",
        ["multiply"] = "*",
        ["divide"] = "/",
        ["modulo"] = "%",
    };

    public override string Type => "value.math";

    public override IReadOnlyList<FlowPin> Inputs =>
        [FlowPin.Number("a"), FlowPin.Choice("operator", Operators), FlowPin.Number("b")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Number("result")];


    public override async Task Evaluate(FlowStep step)
    {
        var (a, b) = (await NumberOf(step, "a"), await NumberOf(step, "b"));
        var @operator = await step.Text("operator");
        if (@operator is "divide" or "modulo" && b == 0)
            throw new FlowNodeFailure($"{@operator} by zero in node {step.Node.Id}");

        var result = @operator switch
        {
            "subtract" => a - b,
            "multiply" => a * b,
            "divide" => a / b,
            "modulo" => a % b,
            "min" => Math.Min(a, b),
            "max" => Math.Max(a, b),
            "round" => Math.Round(a, (int)Math.Clamp(b, 0, 15), MidpointRounding.AwayFromZero),
            _ => a + b,
        };

        step.Output("result", JsonValue.Create(result));
    }


    public override string Describe(FlowStep step)
    {
        var (a, b, @operator) = (step.ShownInput("a"), step.ShownInput("b"), step.ReadText("operator"));
        var operation = Symbols.TryGetValue(@operator, out var symbol) ? $"{a} {symbol} {b}" : $"{@operator}({a}, {b})";
        return $"{operation} → {step.ShownOutput("result")}";
    }


    static async Task<double> NumberOf(FlowStep step, string pin)
    {
        var value = await step.Value(pin);
        return FlowValues.Number(value) ?? throw new FlowNodeFailure(
            $"{pin} of node {step.Node.Id} must be a number, got {FlowValues.Text(value)}");
    }
}
