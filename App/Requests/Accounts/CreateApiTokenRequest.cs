using App.Infrastructure.Security;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Accounts;

public sealed class CreateApiTokenRequest : Request
{
    public const int MaxDays = 3650;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= 100,
                        "{key} must contain between 1 and 100 characters"),
                ["scope"] = Param.String().InArray(ApiTokenService.Scopes),
                // Left out or null, the token never expires
                ["expires_in_days"] = Param.Integer(nullable: true)
                    .WithValueCondition(
                        days => Convert.ToInt64(days) is >= 1 and <= MaxDays,
                        $"{{key}} must be between 1 and {MaxDays}")
                    .Optional(),
            });
}
