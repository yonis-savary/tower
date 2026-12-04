using Cube.Security.RateLimiting;

namespace App.Domain.Webhooks;

public sealed class WebhookRateLimiter : RateLimiter
{
    public const int MaxCalls = 60;

    protected override int Limit => MaxCalls;

    protected override TimeSpan Window => TimeSpan.FromMinutes(1);
}
