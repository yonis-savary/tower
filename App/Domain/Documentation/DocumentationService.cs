using System.Text;
using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Documentation;

public sealed class DocumentationService(Database database, HistoryService history)
{
    // A TEXT column holds 64 KiB
    public const int MaxContentBytes = 65535;
    public const int MaxTags = 20;
    public const int MaxTagLength = 40;

    static readonly string[] WithAuthor = ["_updated_by"];


    // Sorted by title, with their last author
    public async Task<IReadOnlyList<DocPage>> ListPages(
        long workspace,
        string? search = null,
        string? tag = null,
        bool includeArchived = false)
    {
        var query = DocPage.Select(WithAuthor).Where("workspace", workspace);
        if (!includeArchived)
            query.Where("archived_at", null);
        if (!string.IsNullOrEmpty(search))
        {
            var pattern = $"%{Query.EscapeLike(search)}%";
            query.WhereGroup(group => group
                .Where("title", pattern, "LIKE")
                .Or()
                .Where("content", pattern, "LIKE"));
        }

        var pages = await query
            .Order("title", "ASC")
            .Order("id", "ASC")
            .FetchAsync();

        return [.. pages.Where(page => tag is null || page.TagList.Contains(tag))];
    }


    public Task<DocPage?> FindPage(long workspace, long id) =>
        DocPage.Select(WithAuthor)
            .Where("id", id)
            .Where("workspace", workspace)
            .FirstAsync();


    public async Task<DocumentationOutcome<DocPage>> CreatePage(
        long workspace,
        long user,
        string title,
        string content,
        long? parent,
        IEnumerable<string> tags)
    {
        if (parent is not null && await FindPage(workspace, parent.Value) is null)
            return DocumentationRefusal.InvalidParent(parent.Value);

        var now = DateTime.UtcNow;
        var page = await new DocPage
        {
            Workspace = workspace,
            Parent = parent,
            Title = title,
            Content = content,
            Tags = NormalizeTags(tags),
            Version = 1,
            CreatedBy = user,
            UpdatedBy = user,
            CreatedAt = now,
            UpdatedAt = now,
        }.SaveAsync();

        await SaveVersion(page, user);
        await Log(page, "doc.page.created", user);

        return (await FindPage(workspace, page.Id))!;
    }


    // A change of title, content or tags makes a new version, a move or an archiving does not. Archiving or restoring a
    // page does the same to all its sub-pages. `expectedVersion` is the version the change was made from: null
    // overwrites whatever is there
    public async Task<DocumentationOutcome<DocPage>> UpdatePage(
        DocPage page,
        long user,
        long? expectedVersion,
        string title,
        string content,
        IEnumerable<string> tags,
        long? parent,
        bool archived)
    {
        if (expectedVersion is not null && expectedVersion != page.Version)
            return DocumentationRefusal.Conflict(expectedVersion.Value, page.Version);
        if (parent != page.Parent && parent is not null && !await CanBeParent(page, parent.Value))
            return DocumentationRefusal.InvalidParent(parent.Value);

        var normalized = NormalizeTags(tags);
        var rewritten = title != page.Title || content != page.Content || !normalized.SequenceEqual(page.TagList);
        var moved = parent != page.Parent;
        var archiving = archived != page.IsArchived;
        if (!rewritten && !moved && !archiving)
            return page;

        var previousTitle = page.Title;
        var now = DateTime.UtcNow;
        page.Title = title;
        page.Content = content;
        page.Tags = normalized;
        page.Parent = parent;
        if (archiving)
            page.ArchivedAt = archived ? now : null;
        page.UpdatedBy = user;
        page.UpdatedAt = now;
        if (rewritten)
            page.Version++;
        await page.SaveAsync();

        if (rewritten)
        {
            await SaveVersion(page, user);
            await Log(
                page,
                "doc.page.updated",
                user,
                previousTitle != title ? new() { ["previous_title"] = previousTitle } : null);
        }

        if (moved)
            await Log(
                page,
                "doc.page.moved",
                user,
                new() { ["parent"] = parent is null ? null : (await DocPage.FindAsync(parent.Value))?.Title });
        if (archiving)
            await Log(
                page,
                archived ? "doc.page.archived" : "doc.page.restored",
                user,
                new() { ["sub_pages"] = await ArchiveBelow(page, user, archived) });

        return (await FindPage(page.Workspace, page.Id))!;
    }


    // The number of sub-pages that changed state
    async Task<int> ArchiveBelow(DocPage page, long user, bool archived)
    {
        var below = (await BranchOf(page)).Skip(1)
            .Cast<object?>()
            .ToList();
        if (below.Count == 0)
            return 0;

        var changing = await DocPage.Select()
            .Where("id", below)
            .Where("archived_at", null, archived ? "=" : "<>")
            .FetchAsync();
        if (changing.Count == 0)
            return 0;

        var now = DateTime.UtcNow;
        await DocPage.Update()
            .Set("archived_at", archived ? now : null)
            .Set("updated_by", user)
            .Set("updated_at", now)
            .Where("id", changing.Select(child => (object?)child.Id).ToList())
            .ExecuteAsync();

        return changing.Count;
    }


    // Replaces passages of the content, each one found exactly once, all or none
    public Task<DocumentationOutcome<DocPage>> EditPage(
        DocPage page,
        long user,
        long? expectedVersion,
        IReadOnlyList<(string Old, string New)> edits)
    {
        var content = page.Content;
        for (var index = 0; index < edits.Count; index++)
        {
            var (old, replacement) = edits[index];
            var matches = Occurrences(content, old);
            if (matches != 1)
                return Task.FromResult<DocumentationOutcome<DocPage>>(
                    DocumentationRefusal.EditNotFound(index, matches));

            content = content.Replace(old, replacement, StringComparison.Ordinal);
        }

        var bytes = Encoding.UTF8.GetByteCount(content);
        if (bytes > MaxContentBytes)
            return Task.FromResult<DocumentationOutcome<DocPage>>(DocumentationRefusal.ContentTooLong(bytes));

        return UpdatePage(page, user, expectedVersion, page.Title, content, page.TagList, page.Parent, page.IsArchived);
    }


    // Deletes the page with its sub-pages and their versions, when the user may delete each of them
    public async Task<DocumentationRefusal?> DeletePage(DocPage page, long user)
    {
        if (!await CanDelete(page, user))
            return DocumentationRefusal.CannotDelete(page.Id);

        // Any member may move a page: the right on the root alone would let them delete anyone's page under their own
        var branch = await BranchOf(page);
        if (await ProtectedFrom(branch, page.Workspace, user) is { Count: > 0 } protectedPages)
            return DocumentationRefusal.CannotDeleteSubPages(page.Id, protectedPages);

        await database.TransactionAsync(_ => DeletePages(branch));
        await history.Log(
            page.Workspace,
            "doc.page.deleted",
            new Dictionary<string, object?>
            {
                ["title"] = page.Title,
                ["page"] = page.Id,
                ["sub_pages"] = branch.Count - 1,
            },
            user: user);

        return null;
    }


    // The member who created the page, or the author of its workspace
    public static async Task<bool> CanDelete(DocPage page, long user) =>
        page.CreatedBy == user || (await Workspace.FindAsync(page.Workspace))?.Author == user;


    // The pages the user may not delete
    static async Task<IReadOnlyList<long>> ProtectedFrom(IReadOnlyList<long> pages, long workspace, long user)
    {
        if ((await Workspace.FindAsync(workspace))?.Author == user)
            return [];

        var others = await DocPage.Select()
            .Where("id", pages.Cast<object?>().ToList())
            .Where("created_by", user, "<>")
            .FetchAsync();

        return [.. others.Select(other => other.Id)];
    }


    // Inside the transaction of the caller
    public async Task DeleteWorkspacePages(long workspace)
    {
        var pages = await DocPage.Select()
            .Where("workspace", workspace)
            .FetchAsync();
        await DeletePages([.. pages.Select(page => page.Id)]);
    }


    // Newest first, with their author
    public Task<Bunch<DocPageVersion>> VersionsOf(DocPage page) =>
        DocPageVersion.Select(["_user"])
            .Where("page", page.Id)
            .Order("version", "DESC")
            .ToBunchAsync();


    public async Task<DocPageVersion?> FindVersion(long workspace, long id) =>
        await DocPageVersion.Select(["_user"])
            .Where("id", id)
            .FirstAsync() is { } version && await FindPage(workspace, version.Page) is not null
            ? version
            : null;


    // The version a page is at is kept whatever its age: the history pane always shows who wrote it
    public void PurgeExpiredVersions(HistoryConfiguration configuration) =>
        database.Exec(
            """
            DELETE FROM doc_page_version WHERE created_at < {}
                AND NOT EXISTS (SELECT 1 FROM doc_page WHERE doc_page.id = doc_page_version.page AND doc_page.version = doc_page_version.version)
            """,
            DateTime.UtcNow.AddDays(-configuration.RetentionDays));


    // The page and every page below it
    static async Task<IReadOnlyList<long>> BranchOf(DocPage page)
    {
        var branch = new List<long> { page.Id };
        List<long> level = [page.Id];
        while (level.Count > 0)
        {
            var children = await DocPage.Select()
                .Where("parent", level.Cast<object?>().ToList())
                .FetchAsync();
            level = [.. children.Select(child => child.Id)];
            branch.AddRange(level);
        }

        return branch;
    }


    static async Task DeletePages(IReadOnlyList<long> pages)
    {
        if (pages.Count == 0)
            return;

        var ids = pages.Cast<object?>().ToList();
        // The pages reference each other: MySQL checks the key row by row, in no given order
        await DocPage.Update()
            .Set("parent", null)
            .Where("id", ids)
            .ExecuteAsync();
        await DocPageVersion.Delete()
            .Where("page", ids)
            .ExecuteAsync();
        await SprintDocPage.Delete()
            .Where("page", ids)
            .ExecuteAsync();
        await DocPage.Delete()
            .Where("id", ids)
            .ExecuteAsync();
    }


    async Task<bool> CanBeParent(DocPage page, long parent)
    {
        var ancestor = await FindPage(page.Workspace, parent);
        while (ancestor is not null)
        {
            if (ancestor.Id == page.Id)
                return false;
            if (ancestor.Parent is null)
                return true;

            ancestor = await DocPage.FindAsync(ancestor.Parent.Value);
        }

        return false;
    }


    static Task<DocPageVersion> SaveVersion(DocPage page, long user) =>
        new DocPageVersion
        {
            Page = page.Id,
            Version = page.Version,
            Title = page.Title,
            Content = page.Content,
            Tags = page.TagList.Cast<object?>().ToList(),
            User = user,
            Token = HistoryActor.Instance.TokenName,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();


    static List<string> NormalizeTags(IEnumerable<string> tags) =>
    [
        .. tags.Select(tag => tag.Trim())
            .Where(tag => tag != "")
            .Distinct()
            .Order(StringComparer.Ordinal)
    ];


    static int Occurrences(string content, string passage)
    {
        var count = 0;
        for (var index = content.IndexOf(passage, StringComparison.Ordinal);
             index >= 0;
             index = content.IndexOf(passage, index + passage.Length, StringComparison.Ordinal))
            count++;

        return count;
    }


    Task<History> Log(DocPage page, string type, long user, Dictionary<string, object?>? details = null)
    {
        var written = new Dictionary<string, object?>
        {
            ["title"] = page.Title,
            ["page"] = page.Id,
            ["version"] = page.Version,
        };
        foreach (var (key, value) in details ?? [])
            written[key] = value;

        return history.Log(page.Workspace, type, written, user: user);
    }
}
