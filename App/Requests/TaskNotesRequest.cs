using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public class TaskNotesRequest : Request
{
    public override Rule GetRules() => Rules();


    // Not trimmed: the indentation of the first line is part of the syntax
    protected static ObjectParam Rules() => Param.Object(new() { ["text"] = Param.String(trim: false) });
}
