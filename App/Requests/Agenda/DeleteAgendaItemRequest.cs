using App.Domain.Agenda;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

public sealed class DeleteAgendaItemRequest : Request
{
    public override Rule GetRules()
    {
        var rules = new Dictionary<string, Rule>
        {
            ["occurrence"] = Param.Date(nullable: true).Optional(),
            ["scope"] = Param.String(nullable: true)
                .InArray(AgendaService.Scopes)
                .Optional(),
        };
        return Param.Object(rules);
    }
}
