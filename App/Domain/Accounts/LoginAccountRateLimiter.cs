using Cube.Security.RateLimiting;

namespace App.Domain.Accounts;

public sealed class LoginAccountRateLimiter : RateLimiter
{
    public const int MaxFailures = 5;

    protected override int Limit => MaxFailures;

    protected override TimeSpan Window => TimeSpan.FromMinutes(15);
}
