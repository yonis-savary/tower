using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Documentation;

public sealed class CreateDocPageRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["title"] = DocPageFields.Title(),
                ["content"] = DocPageFields.Content().Optional(),
                ["parent"] = Param.Integer(nullable: true).Optional(),
                ["tags"] = DocPageFields.Tags().Optional(),
            });
}
