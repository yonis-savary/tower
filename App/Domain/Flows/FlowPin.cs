using System.Text.Json.Nodes;

namespace App.Domain.Flows;

public enum FlowPinType
{
    Exec,
    Text,
    Boolean,
    Number,
    Json,
    Secret,
    Variable,
}

// `Connectable` false: a setting of the node, given inline only; `Inline` false: a value that only an edge brings.
// `Options` lists the inline values a text pin accepts, `Multiline` asks the editor for a text area (a script, a body)
public sealed record FlowPin(
    string Name,
    FlowPinType Type,
    JsonNode? Default = null,
    bool Connectable = true,
    IReadOnlyList<string>? Options = null,
    bool Multiline = false,
    bool Inline = true)
{
    public static FlowPin Exec(string name) => new(name, FlowPinType.Exec);


    public static FlowPin Text(string name, string? fallback = "") => new(name, FlowPinType.Text, fallback);


    public static FlowPin Setting(string name, string fallback = "") =>
        new(name, FlowPinType.Text, fallback, Connectable: false);


    public static FlowPin Code(string name, string fallback = "") =>
        new(
            name,
            FlowPinType.Text,
            fallback,
            Connectable: false,
            Multiline: true);


    public static FlowPin NumberSetting(string name, double fallback) =>
        new(
            name,
            FlowPinType.Number,
            fallback,
            Connectable: false);


    public static FlowPin Choice(string name, IReadOnlyList<string> options) =>
        new(
            name,
            FlowPinType.Text,
            options[0],
            Connectable: false,
            Options: options);


    public static FlowPin Boolean(string name, bool fallback = false) => new(name, FlowPinType.Boolean, fallback);


    public static FlowPin BooleanSetting(string name, bool fallback = false) =>
        new(
            name,
            FlowPinType.Boolean,
            fallback,
            Connectable: false);


    public static FlowPin Number(string name, double fallback = 0) => new(name, FlowPinType.Number, fallback);


    public static FlowPin Json(string name, JsonNode? fallback = null) => new(name, FlowPinType.Json, fallback);


    public static FlowPin Wired(string name) => new(name, FlowPinType.Json, Inline: false);


    public static FlowPin Secret(string name = SecretName) => new(name, FlowPinType.Secret, "", Connectable: false);


    public const string SecretName = "secret";


    // A setting naming a variable of the flow, which the editor offers to pick
    public static FlowPin Variable(string name) => new(name, FlowPinType.Variable, "", Connectable: false);


    public bool IsExec => Type == FlowPinType.Exec;


    // A data pin takes any value, converted when read (FlowValues)
    public bool Accepts(FlowPin source) => IsExec == source.IsExec;
}
