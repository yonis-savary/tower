using App.Domain.Integrations;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

// The forge of a repository, needed only when the workspace has several
public static class ForgeSource
{
    public const string Key = "source";


    public static Param Param() =>
        Cube.Web.Http.Rules.Param.String()
            .InArray(IntegrationService.ForgeTypes)
            .Optional();
}
