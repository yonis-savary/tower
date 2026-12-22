using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

public sealed class UpdateAgendaItemRequest : AgendaItemRequest
{
    protected override Dictionary<string, Rule> FieldRules()
    {
        var rules = base.FieldRules();
        foreach (var (key, rule) in OccurrenceRules())
            rules[key] = rule;
        return rules;
    }
}
