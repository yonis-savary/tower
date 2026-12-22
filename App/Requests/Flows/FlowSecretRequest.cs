using System.Text.RegularExpressions;
using App.Domain.Flows;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Flows;

public sealed partial class FlowSecretRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = NameRule(),
                ["value"] = ValueRule(),
            });


    public static Param NameRule() =>
        Param.String()
            .WithValueCondition(
                name => NamePattern().IsMatch((string)name!),
                "{key} must contain between 1 and 100 letters, digits, dots, dashes or underscores");


    public static Param ValueRule() =>
        Param.String()
            .WithValueCondition(
                value => ((string)value!).Length is > 0 and <= FlowSecretService.MaxValueLength,
                $"{{key}} must contain between 1 and {FlowSecretService.MaxValueLength} characters");


    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex NamePattern();
}
