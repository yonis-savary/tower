using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Documentation;

// A left out field is kept
public sealed class UpdateDocPageRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["title"] = DocPageFields.Title().Optional(),
                ["content"] = DocPageFields.Content().Optional(),
                ["tags"] = DocPageFields.Tags().Optional(),
                // Null makes it a top-level page
                ["parent"] = Param.Integer(nullable: true).Optional(),
                ["archived"] = Param.Boolean().Optional(),
                ["version"] = Param.Integer().Optional(),
            });


    public bool Gives(string key) => ((IReadOnlyDictionary<string, object?>)Validated()!).ContainsKey(key);
}
