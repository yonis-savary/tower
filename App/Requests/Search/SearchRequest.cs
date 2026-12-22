using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Search;

public sealed class SearchRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["q"] = Param.String()
                    .WithValueCondition(
                        text => ((string)text!).Length is >= 2 and <= 100,
                        "{key} must contain between 2 and 100 characters"),
            });
}
