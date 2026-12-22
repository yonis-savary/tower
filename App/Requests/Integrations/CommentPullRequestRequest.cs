using System.Text.RegularExpressions;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class CommentPullRequestRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
                new()
                {
                    [ForgeSource.Key] = ForgeSource.Param(),
                    ["body"] = Param.String()
                        .WithValueCondition(
                            body => (string)body! != "",
                            "{key} must not be empty"),
                    // The comment answered: its thread gives the file and the line
                    ["parent"] = Param.String()
                        .WithValueCondition(
                            parent => Digits().IsMatch((string)parent!),
                            "{key} must be the id of a comment of the pull request")
                        .Optional(),
                    ["path"] = Param.String().Optional(),
                    ["line"] = Param.Integer()
                        .WithValueCondition(
                            line => Convert.ToInt64(line) >= 1,
                            "{key} must be a line number, from 1")
                        .Optional(),
                })
            .WithValueCondition(
                values => !Has(values, "line") || Has(values, "path"),
                "{key} needs a path for its line")
            .WithValueCondition(
                values => !Has(values, "parent") || !Has(values, "path"),
                "{key} answers a thread, which already gives the file and the line: leave path and line out");


    static bool Has(object? values, string key) =>
        ((IReadOnlyDictionary<string, object?>)values!).GetValueOrDefault(key) is not null;


    [GeneratedRegex(@"^\d+$")]
    private static partial Regex Digits();
}
