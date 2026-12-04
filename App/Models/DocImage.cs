using App.Domain.Documentation;

namespace App.Models;

public partial class DocImage
{
    public string Url => DocumentationImages.UrlOf(this);

    public string Markdown => $"![{Name.Replace("]", "").Replace("[", "")}]({Url})";
}
