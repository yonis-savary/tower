using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class DocImageResource : ModelResource<DocImage>
{
    public override object ToOutput(DocImage image) =>
        new
        {
            id = image.Id,
            name = image.Name,
            type = image.Type,
            size = image.Size,
            url = image.Url,
            markdown = image.Markdown,
        };
}
