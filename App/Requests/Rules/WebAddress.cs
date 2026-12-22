using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static class WebAddress
{
    public const int MaxLength = 2000;


    // It becomes the href of a link, where javascript: would run
    public static Param Param(bool nullable = false) =>
        Cube.Web.Http.Rules.Param.String(nullable: nullable)
            .WithValueCondition(
                url => ((string)url!).Length <= MaxLength && IsWebAddress((string)url),
                $"{{key}} must be an http or https address of at most {MaxLength} characters");


    static bool IsWebAddress(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address)
        && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
        && address.Host != "";
}
