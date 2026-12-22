using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Documentation;

public sealed class UploadDocImageRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= 255,
                        "{key} must contain between 1 and 255 characters"),
                ["content"] = UploadRule.FromBase64(),
            });
}
