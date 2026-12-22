using Cube.Web.Http.Client;

namespace App.Infrastructure.Favicons;

// A link is typed by a user: it must not make Tower read its own network
public class FaviconPageFetcher : HttpFetcher
{
    public override bool IsPublicOnly => true;

    public override TimeSpan Timeout => TimeSpan.FromSeconds(5);

    public override long MaxBodyBytes => 1024 * 1024;

    public override int MaxRedirections => 3;

    public override string UserAgent => "Mozilla/5.0 (compatible; Tower favicon reader)";
}
