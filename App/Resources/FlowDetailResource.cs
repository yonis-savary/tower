using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("last_run")]
public sealed class FlowDetailResource : ModelResource<Flow>
{
    public override object ToOutput(Flow flow)
    {
        var output = FlowResource.Fields(flow);
        output["graph"] = flow.Graph;
        return output;
    }
}
