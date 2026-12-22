using App.Domain.Events;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("description", "parameters.*.default")]
public sealed class QuickActionResource : ModelResource<QuickAction>
{
    public override object ToOutput(QuickAction action) =>
        new
        {
            id = action.Id,
            name = action.Name,
            description = action.Description,
            type = action.Type,
            payload = action.Payload,
            parameters = PayloadTemplate.Parameters(action.Payload)
                .Select(parameter => new
                {
                    name = parameter.Name,
                    @default = parameter.Default,
                }),
        };
}
