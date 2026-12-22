using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

public sealed class CreateSprintRequest : Request
{
    const int MaxLength = 100;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= MaxLength,
                        $"{{key}} must contain between 1 and {MaxLength} characters"),
            });
}
