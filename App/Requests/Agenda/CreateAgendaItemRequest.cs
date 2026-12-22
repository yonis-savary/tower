using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

public sealed class CreateAgendaItemRequest : AgendaItemRequest
{
    protected override Dictionary<string, Rule> FieldRules()
    {
        var rules = base.FieldRules();
        rules["workspace"] = Param.Integer().Optional();
        return rules;
    }
}
