using Cube.Web.Helpers;
using Cube.Web.Http;
using Cube.Web.Routing;

namespace App.Infrastructure.Web;

// Its own cache policy: Firefox never stores the favicon of a response without one, and bookmarks stay without an icon
public sealed class FrontendServer(string directory) : StaticServer(directory)
{
    // Vite puts a content hash in every file name of assets/: a new build never reuses a URL
    const string Immutable = "public, max-age=31536000, immutable";

    // index.html, icons, manifest: kept, but checked again on each use to follow deployments
    const string Revalidate = "no-cache";


    public override void Routes(Router router)
    {
        if (IndexFile is not { } index)
            return;

        router.AddRoutes(Route.Get("/{any:any}", () => WithCachePolicy(Response.File(index), Revalidate)));
    }


    public override async Task<Response?> Handle(Request request) =>
        await base.Handle(request) is { } response
            ? WithCachePolicy(
                response,
                request.Path.StartsWith("/assets/", StringComparison.Ordinal) ? Immutable : Revalidate)
            : null;


    static Response WithCachePolicy(Response response, string policy) =>
        response.WithHeaders(new Dictionary<string, string> { ["Cache-Control"] = policy });
}
