using App.Domain.Tasks;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

public sealed class MoveTaskRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["sprint"] = Param.Integer(nullable: true),
                ["status"] = Param.String().InArray(TaskService.Statuses),
                ["ordered"] = Param.Array(Param.Integer()).Optional(),
            });
}
