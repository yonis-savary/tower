using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Accounts;

public sealed class LoginRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["email"] = RegisterRequest.EmailRule(),
                ["password"] = Param.String(trim: false),
            });
}
