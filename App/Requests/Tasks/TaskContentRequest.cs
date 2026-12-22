using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

public class TaskContentRequest : Request
{
    public const int MaxTitle = 255;
    public const int MaxDescription = 20000;


    public override Rule GetRules() => Rules();


    protected static ObjectParam Rules() =>
        Param.Object(
            new()
            {
                ["title"] = Param.String()
                    .WithValueCondition(
                        title => ((string)title!).Length is > 0 and <= MaxTitle,
                        $"{{key}} must contain between 1 and {MaxTitle} characters"),
                ["description"] = Param.String()
                    .WithValueCondition(
                        description => ((string)description!).Length <= MaxDescription,
                        "{key} is too long")
                    .Optional(),
                // Left out, an update keeps the current link; null removes it
                ["link"] = WebAddress.Param(nullable: true).Optional(),
            });
}
