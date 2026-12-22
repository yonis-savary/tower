using App.Domain.Integrations;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class SearchPullRequestsRequest : Request
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                ["branch"] = Param.String().Optional(),
                ["state"] = Param.String()
                    .InArray(PullRequestData.States)
                    .Optional(),
                ["limit"] = Param.Integer()
                    .WithValueCondition(
                        limit => Convert.ToInt64(limit) is >= 1 and <= MaxLimit,
                        $"{{key}} must be between 1 and {MaxLimit}")
                    .Optional(),
            });
}
