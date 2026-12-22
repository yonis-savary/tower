using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Documentation;

public sealed class ListDocPagesRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["search"] = Param.String().Optional(),
                ["tag"] = Param.String().Optional(),
                ["include_archived"] = Param.Boolean().Optional(),
            });
}
