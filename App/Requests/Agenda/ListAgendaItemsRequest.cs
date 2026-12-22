using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

public sealed class ListAgendaItemsRequest : AgendaRangeRequest
{
    protected override Dictionary<string, Rule> FieldRules()
    {
        var rules = base.FieldRules();
        rules["participants"] = IdList("user");
        return rules;
    }


    public IReadOnlyList<long>? Participants() => Ids("participants");
}
