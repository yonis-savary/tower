using App.Domain.AccessKeys.Connector;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.AccessKeys;

public sealed class CreateDownloadLinkRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["secret"] = Param.String(trim: false),
                ["format"] = Param.String().InArray(ConfigDownloadService.Formats),
            });
}
