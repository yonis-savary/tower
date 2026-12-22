using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("opened_at", "closed_at", "links.*.label")]
public sealed class SprintResource(
    SprintLinkResource links,
    SprintDocPageResource docPages,
    SprintDiagramResource diagrams) : ModelResource<Sprint>
{
    public override object ToOutput(Sprint sprint) =>
        new
        {
            id = sprint.Id,
            name = sprint.Name,
            state = sprint.State,
            opened_at = sprint.OpenedAt,
            closed_at = sprint.ClosedAt,
            links = links.Of(sprint.Links.Values.OrderBy(link => link.Id)),
            doc_pages = docPages.Of(sprint.DocPages.Values.OrderBy(link => link.Id)),
            diagrams = diagrams.Of(sprint.Diagrams.Values.OrderBy(link => link.Id)),
        };
}
