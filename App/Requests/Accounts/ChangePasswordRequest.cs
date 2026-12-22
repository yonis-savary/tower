using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Accounts;

public sealed class ChangePasswordRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["current_password"] = Param.String(trim: false),
                ["new_password"] = RegisterRequest.NewPasswordRule(),
            });
}
