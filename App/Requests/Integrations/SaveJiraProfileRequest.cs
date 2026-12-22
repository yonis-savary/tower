using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class SaveJiraProfileRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                // Without name, the profile shows the name of its board
                ["name"] = Param.String(nullable: true)
                    .WithValueCondition(
                        name => ((string?)name ?? "").Trim().Length <= 100,
                        "{key} must contain at most 100 characters")
                    .Optional(),
                ["board"] = Param.Integer()
                    .WithValueCondition(
                        board => Convert.ToInt64(board) > 0,
                        "{key} must be the id of a Jira board"),
                // The filter is wrapped in Tower's own query, which carries the only ORDER BY
                ["jql"] = Param.String(nullable: true)
                    .WithValueCondition(
                        jql => ((string?)jql ?? "").Trim().Length <= 1000 && !OrderBy().IsMatch((string?)jql ?? ""),
                        "{key} must be a JQL condition of at most 1000 characters, without ORDER BY")
                    .Optional(),
            });


    public string? Name() => TextOrNull("name");


    public long Board() => Validated<long>("board");


    public string? Jql() => TextOrNull("jql");


    string? TextOrNull(string key) => Validated<string?>(key)?.Trim() is { Length: > 0 } text ? text : null;


    [GeneratedRegex(@"\border\s+by\b", RegexOptions.IgnoreCase)]
    private static partial Regex OrderBy();
}
