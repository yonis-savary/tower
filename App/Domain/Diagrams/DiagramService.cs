using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Diagrams;

public sealed class DiagramService(Database database, HistoryService history)
{
    public const int MaxTitleLength = 255;
    public const int MaxContentBytes = 512 * 1024;
    public const string EmptyContent = """{"nodes":[],"edges":[],"layout":{}}""";

    static readonly string[] WithAuthor = ["_updated_by"];


    public Task<Bunch<Diagram>> List(long workspace, string? search = null)
    {
        var query = Diagram.Select(WithAuthor).Where("workspace", workspace);
        if (!string.IsNullOrEmpty(search))
            query.Where("title", $"%{Query.EscapeLike(search)}%", "LIKE");

        return query.Order("title", "ASC")
            .Order("id", "ASC")
            .ToBunchAsync();
    }


    public Task<Diagram?> Find(long workspace, long id) =>
        Diagram.Select(WithAuthor)
            .Where("id", id)
            .Where("workspace", workspace)
            .FirstAsync();


    public async Task<DiagramOutcome<Diagram>> Create(long workspace, long user, string title, string? content)
    {
        var checkedContent = DiagramCheck.Check(content ?? EmptyContent);
        if (checkedContent.Problem is { } problem)
            return DiagramRefusal.InvalidContent(problem);

        var now = DateTime.UtcNow;
        var diagram = await new Diagram
        {
            Workspace = workspace,
            Title = title,
            Content = checkedContent.Content!,
            Version = 1,
            CreatedBy = user,
            UpdatedBy = user,
            CreatedAt = now,
            UpdatedAt = now,
        }.SaveAsync();

        await SaveVersion(diagram, user);
        await Log(diagram, "diagram.created", user);

        return (await Find(workspace, diagram.Id))!;
    }


    // `expectedVersion` is the version the change was made from: null overwrites whatever is there
    public async Task<DiagramOutcome<Diagram>> Update(
        Diagram diagram,
        long user,
        long? expectedVersion,
        string title,
        string content)
    {
        if (expectedVersion is not null && expectedVersion != diagram.Version)
            return DiagramRefusal.Conflict(expectedVersion.Value, diagram.Version);

        var checkedContent = DiagramCheck.Check(content);
        if (checkedContent.Problem is { } problem)
            return DiagramRefusal.InvalidContent(problem);
        if (title == diagram.Title && checkedContent.Content == diagram.Content)
            return diagram;

        var previousTitle = diagram.Title;
        diagram.Title = title;
        diagram.Content = checkedContent.Content!;
        diagram.UpdatedBy = user;
        diagram.UpdatedAt = DateTime.UtcNow;
        diagram.Version++;
        await diagram.SaveAsync();

        await SaveVersion(diagram, user);
        await Log(
            diagram,
            "diagram.updated",
            user,
            previousTitle != title ? new() { ["previous_title"] = previousTitle } : null);

        return (await Find(diagram.Workspace, diagram.Id))!;
    }


    public async Task<DiagramRefusal?> Delete(Diagram diagram, long user)
    {
        if (diagram.CreatedBy != user && (await Workspace.FindAsync(diagram.Workspace))?.Author != user)
            return DiagramRefusal.CannotDelete(diagram.Id);

        await database.TransactionAsync(_ => DeleteAll([diagram.Id]));
        await history.Log(
            diagram.Workspace,
            "diagram.deleted",
            new Dictionary<string, object?>
            {
                ["title"] = diagram.Title,
                ["diagram"] = diagram.Id,
            },
            user: user);

        return null;
    }


    // Inside the transaction of the caller
    public async Task DeleteWorkspaceDiagrams(long workspace)
    {
        var diagrams = await Diagram.Select()
            .Where("workspace", workspace)
            .FetchAsync();
        await DeleteAll([.. diagrams.Select(diagram => diagram.Id)]);
    }


    public Task<Bunch<DiagramVersion>> VersionsOf(Diagram diagram) =>
        DiagramVersion.Select(["_user"])
            .Where("diagram", diagram.Id)
            .Order("version", "DESC")
            .ToBunchAsync();


    public async Task<DiagramVersion?> FindVersion(long workspace, long id) =>
        await DiagramVersion.Select(["_user"])
            .Where("id", id)
            .FirstAsync() is { } version && await Find(workspace, version.Diagram) is not null
            ? version
            : null;


    // The version a diagram is at is kept whatever its age: the history pane always shows who drew it
    public void PurgeExpiredVersions(HistoryConfiguration configuration) =>
        database.Exec(
            """
            DELETE FROM diagram_version WHERE created_at < {}
                AND NOT EXISTS (SELECT 1 FROM diagram WHERE diagram.id = diagram_version.diagram AND diagram.version = diagram_version.version)
            """,
            DateTime.UtcNow.AddDays(-configuration.RetentionDays));


    static async Task DeleteAll(IReadOnlyList<long> diagrams)
    {
        if (diagrams.Count == 0)
            return;

        var ids = diagrams.Cast<object?>().ToList();
        await DiagramVersion.Delete()
            .Where("diagram", ids)
            .ExecuteAsync();
        await SprintDiagram.Delete()
            .Where("diagram", ids)
            .ExecuteAsync();
        await Diagram.Delete()
            .Where("id", ids)
            .ExecuteAsync();
    }


    static Task<DiagramVersion> SaveVersion(Diagram diagram, long user) =>
        new DiagramVersion
        {
            Diagram = diagram.Id,
            Version = diagram.Version,
            Title = diagram.Title,
            Content = diagram.Content,
            User = user,
            Token = HistoryActor.Instance.TokenName,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();


    Task<History> Log(Diagram diagram, string type, long user, Dictionary<string, object?>? details = null)
    {
        var written = new Dictionary<string, object?>
        {
            ["title"] = diagram.Title,
            ["diagram"] = diagram.Id,
            ["version"] = diagram.Version,
        };
        foreach (var (key, value) in details ?? [])
            written[key] = value;

        return history.Log(diagram.Workspace, type, written, user: user);
    }
}
