namespace App.Infrastructure.Favicons;

public sealed class FaviconImageFetcher : FaviconPageFetcher
{
    public const long MaxImageBytes = 256 * 1024;

    public override long MaxBodyBytes => MaxImageBytes;
}
