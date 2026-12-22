using System.Globalization;
using System.Text;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Accounts;

public sealed class RegisterRequest : Request
{
    const int PasswordMinLength = 8;

    // bcrypt silently ignores anything beyond
    const int PasswordMaxBytes = 72;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["email"] = EmailRule(),
                ["password"] = NewPasswordRule(),
            });


    public static Param EmailRule() => Param.Email().WithValueTransformer(email => ((string)email!).ToLowerInvariant());


    public static Param NewPasswordRule() =>
        Param.String(trim: false)
            .WithValueCondition(
                password => new StringInfo((string)password!).LengthInTextElements >= PasswordMinLength
                            && Encoding.UTF8.GetByteCount((string)password!) <= PasswordMaxBytes,
                "{key} must contain at least 8 characters and at most 72 bytes");
}
