using App.Infrastructure.Favicons;
using Cube.Web.Http.Client;

namespace Tests.Favicons;

// Not a CubeTestCase: a mocked fetcher answers before the address check, so the refusal is asserted on a real fetch
public sealed class FaviconFetcherTest
{
    [Theory]
    [InlineData("http://127.0.0.1:8081/")]
    [InlineData("http://10.0.0.12/grafana")]
    public async Task PrivateAddressesAreNeverRead(string url)
    {
        using var fetcher = new FaviconPageFetcher();

        var result = await fetcher.Get(url);

        Assert.Equal(HttpFetchFailure.NonPublicAddress, result.Failure);
    }
}
