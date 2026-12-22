using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Documentation;

public sealed class EditDocPageRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["edits"] = Param.Array(
                        Param.Object(
                            new()
                            {
                                ["old_text"] = Param.String(trim: false)
                                    .WithValueCondition(text => ((string)text!).Length > 0, "{key} must not be empty"),
                                ["new_text"] = Param.String(trim: false),
                            }))
                    .MinSize(1),
                ["version"] = Param.Integer().Optional(),
            });


    public IReadOnlyList<(string Old, string New)> Edits() =>
    [
        .. Validated<IEnumerable<object?>>("edits")!
            .Cast<IReadOnlyDictionary<string, object?>>()
            .Select(edit => ((string)edit["old_text"]!, (string)edit["new_text"]!))
    ];
}
