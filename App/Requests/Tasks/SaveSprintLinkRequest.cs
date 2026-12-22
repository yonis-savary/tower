using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

public sealed class SaveSprintLinkRequest : Request
{
    const int MaxLabel = 100;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["url"] = WebAddress.Param(),
                ["label"] = Param.String(nullable: true)
                    .WithValueCondition(
                        label => ((string)label!).Length <= MaxLabel,
                        $"{{key}} must contain at most {MaxLabel} characters")
                    .Optional(),
            });


    // An empty label shows the address, as no label does
    public string? Label() => Validated<string>("label") is { Length: > 0 } label ? label : null;
}
