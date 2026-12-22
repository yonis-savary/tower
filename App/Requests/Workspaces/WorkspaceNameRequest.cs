using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Workspaces;

public class WorkspaceNameRequest : Request
{
    const int MaxLength = 100;


    public override Rule GetRules() => Rules();


    protected static ObjectParam Rules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= MaxLength,
                        $"{{key}} must be between 1 and {MaxLength} characters"),
            });
}
