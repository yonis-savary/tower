using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class CreateTaskNotesRequest : TaskNotesRequest
{
    public override Rule GetRules() => Rules().With(new() { ["sprint"] = Param.Integer(nullable: true).Optional() });
}
