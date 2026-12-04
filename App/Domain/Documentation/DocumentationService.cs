using App.Models;

namespace App.Domain.Documentation;

public sealed class DocumentationService
{
    public async Task<DocPage?> FindPage(long workspace, long id) =>
        await DocPage.FindAsync(id) is { } page && page.Workspace == workspace ? page : null;
}
