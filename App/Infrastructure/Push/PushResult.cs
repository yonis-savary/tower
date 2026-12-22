namespace App.Infrastructure.Push;

// The answer of a push service to one notification: `Status` 0 when it could not be reached, `RetryAfter` the seconds
// its Retry-After asks
public sealed record PushResult(int Status, int? RetryAfter = null)
{
    public bool IsSuccess => Status is >= 200 and < 300;

    // The browser dropped its subscription: it will never accept a notification again
    public bool IsGone => Status is 404 or 410;

    public bool IsRetryable => Status is 0 or 429 or >= 500;
}
