using Cube.Web.Http.Client;

namespace App.Infrastructure.Push;

// The push services of the browsers, public addresses only. Sent from a request or a queue worker: a push service that
// hangs must not hold them
public sealed class PushServiceFetcher : HttpFetcher
{
    public override bool IsPublicOnly => true;

    public override TimeSpan Timeout => TimeSpan.FromSeconds(10);

    public override long MaxBodyBytes => 64 * 1024;

    public override int MaxRedirections => 0;
}
