using Cube.Security.RateLimiting;

namespace App.Domain.Accounts;

public sealed class LoginAddressRateLimiter : RateLimiter
{
    public const int MaxFailures = 50;

    protected override int Limit => MaxFailures;

    protected override TimeSpan Window => TimeSpan.FromMinutes(15);
}
