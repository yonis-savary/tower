using App.Domain.AccessKeys;
using App.Domain.Diagrams;
using App.Domain.Documentation;
using App.Domain.Flows;
using App.Domain.Integrations;
using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Data.Models;
using Cube.Data.Sql;

namespace App.Domain.Workspaces;

public sealed class WorkspaceService(
    Database database,
    AccessKeyService keys,
    FlowService flows,
    IntegrationService integrations,
    DocumentationService documentation,
    DocumentationImages docImages,
    DiagramService diagrams,
    WorkspaceIconService icons)
{
    public static readonly IReadOnlyList<string> Sections =
        ["tasks", "jira", "merge_requests", "documentation", "diagrams", "agenda"];

    public const int MaxAgendaReminderMinutes = 10080;

    public const string McpBlocked = "blocked";
    public const string McpRead = "read";
    public const string McpWrite = "write";

    public static readonly IReadOnlyList<string> McpAccesses = [McpBlocked, McpRead, McpWrite];


    // Being a member of someone else's workspace does not count
    public async Task CreateDefault(User user)
    {
        if (await Workspace.ExistsWhereAsync(new Dictionary<string, object?> { ["author"] = user.Id }))
            return;

        await Create(user.Id, "Mon workspace");
    }


    public Task<Workspace> Create(long userId, string name) =>
        database.TransactionAsync(async transaction =>
        {
            var workspace = await new Workspace
            {
                Name = name,
                Author = userId,
            }.SaveAsync(transaction);
            await new WorkspaceMember
            {
                Workspace = workspace.Id,
                User = userId,
            }.SaveAsync(transaction);
            return workspace;
        });


    // `sections` null keeps the current ones; `agendaReminderMinutes` is only changed when `changesAgendaReminder`
    public Task<Workspace> Update(
        Workspace workspace,
        string name,
        string? accentColor,
        IEnumerable<string>? sections = null,
        string? mcpAccess = null,
        bool changesAgendaReminder = false,
        long? agendaReminderMinutes = null)
    {
        workspace.McpAccess = mcpAccess ?? workspace.McpAccess;
        if (changesAgendaReminder)
            workspace.AgendaReminderMinutes = agendaReminderMinutes;
        workspace.Name = name;
        workspace.AccentColor = accentColor?.ToLowerInvariant();
        if (sections is not null)
            workspace.Sections = Sections.Intersect(sections).ToList();

        return workspace.SaveAsync();
    }


    // null when the user is not a member of this workspace
    public async Task<Workspace?> FindFor(long userId, long workspaceId) =>
        await IsMember(userId, workspaceId) ? await Workspace.FindAsync(workspaceId) : null;


    // Oldest membership first
    public async Task<Bunch<User>> Members(Workspace workspace)
    {
        var memberships = await WorkspaceMember.Select("_user")
            .Where("workspace", workspace.Id)
            .Order("id", "ASC")
            .ToBunchAsync();

        return memberships.Map(membership => membership.UserRelation.Value!);
    }


    // null when no active account has this e-mail; adding someone already member changes nothing
    public async Task<User?> AddMember(Workspace workspace, string email)
    {
        if (await User.FindWhereAsync(new Dictionary<string, object?> { ["email"] = email }) is not
            { DisabledAt: null } user)
            return null;

        if (!await IsMember(user.Id, workspace.Id))
            await new WorkspaceMember
            {
                Workspace = workspace.Id,
                User = user.Id,
            }.SaveAsync();

        return user;
    }


    // false when the user is its last member: a workspace is deleted, never left empty
    public async Task<bool> RemoveMember(Workspace workspace, long userId)
    {
        if (await WorkspaceMember.Select()
                .Where("workspace", workspace.Id)
                .CountAsync() <= 1)
            return false;

        var ofTheMember = new Dictionary<string, object?>
        {
            ["workspace"] = workspace.Id,
            ["user"] = userId,
        };
        await WorkspaceMember.DeleteWhereAsync(ofTheMember);
        // The devices they set up would keep receiving every event of the workspace
        foreach (var key in await keys.CreatedBy(workspace.Id, userId))
            await keys.Revoke(key);
        // Refused once they are gone, but drawn on the home circuit, and valid again if they came back
        await ApiToken.DeleteWhereAsync(ofTheMember);
        await PushSubscription.DeleteWhereAsync(ofTheMember);
        await AgendaItemParticipant.Delete()
            .Where("user", userId)
            .Where("item", IdsOf(AgendaItem.Table, workspace.Id), "IN")
            .ExecuteAsync();

        return true;
    }


    // Everything the workspace holds, in one transaction. No foreign key cascades: children go before the rows they
    // reference
    public async Task Delete(Workspace workspace)
    {
        var id = workspace.Id;
        var imageFiles = await docImages.FilesOf(id);

        await database.TransactionAsync(async _ =>
        {
            await EventDelivery.Delete()
                .Where("history", IdsOf(History.Table, id), "IN")
                .ExecuteAsync();
            // The lines reference each other: MySQL checks the key row by row, in no given order
            await History.Update()
                .Set("parent", null)
                .Where("workspace", id)
                .ExecuteAsync();
            await History.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await SprintLink.Delete()
                .Where("sprint", IdsOf(Sprint.Table, id), "IN")
                .ExecuteAsync();
            await SprintDocPage.Delete()
                .Where("sprint", IdsOf(Sprint.Table, id), "IN")
                .ExecuteAsync();
            await SprintDiagram.Delete()
                .Where("sprint", IdsOf(Sprint.Table, id), "IN")
                .ExecuteAsync();
            await TaskModel.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await Sprint.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            foreach (var integration in await Integration.Select()
                         .Where("workspace", id)
                         .FetchAsync())
                await integrations.Delete(integration);
            await ConfigDownload.Delete()
                .Where("access_key", IdsOf(AccessKey.Table, id), "IN")
                .ExecuteAsync();
            await documentation.DeleteWorkspacePages(id);
            await diagrams.DeleteWorkspaceDiagrams(id);
            await AgendaItemParticipant.Delete()
                .Where("item", IdsOf(AgendaItem.Table, id), "IN")
                .ExecuteAsync();
            await AgendaItemException.Delete()
                .Where("item", IdsOf(AgendaItem.Table, id), "IN")
                .ExecuteAsync();
            await AgendaItem.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await flows.DeleteAllOf(id);

            await AccessKey.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await ApiToken.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await QuickAction.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await PushSubscription.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await DocImage.Delete()
                .Where("workspace", id)
                .ExecuteAsync();
            await WorkspaceMember.Delete()
                .Where("workspace", id)
                .ExecuteAsync();

            await Workspace.Delete()
                .Where("id", id)
                .ExecuteAsync();
        });

        // Once the rows are gone: a failed deletion keeps its files
        icons.DeleteFile(workspace);
        docImages.DeleteFiles(imageFiles);
    }


    public async Task<bool> IsLastWorkspaceOf(long userId) => await Memberships(userId).CountAsync() <= 1;


    // In the order of Sections; a workspace never configured has them all
    public static IReadOnlyList<string> SectionsOf(Workspace workspace)
    {
        // A workspace saved before a section was removed may still list it
        var saved = workspace.Sections is IEnumerable<object?> sections ? sections.OfType<string>() : Sections;
        return [.. Sections.Intersect(saved)];
    }


    public async Task<IReadOnlyList<long>> ReachableIds(long userId)
    {
        // An API token opens the workspace it was created for, never the other ones of its user
        if (HistoryActor.Instance.TokenName is not null)
            return await Current(userId) is { } current ? [current.Id] : [];

        return [.. (await ListFor(userId)).Map(workspace => workspace.Id)];
    }


    public Task<bool> IsMember(long userId, long workspaceId) =>
        WorkspaceMember.ExistsWhereAsync(
            new Dictionary<string, object?>
            {
                ["user"] = userId,
                ["workspace"] = workspaceId,
            });


    // Oldest membership first
    public async Task<Bunch<Workspace>> ListFor(long userId)
    {
        var memberships = await Memberships(userId).ToBunchAsync();
        return memberships.Map(membership => membership.WorkspaceRelation.Value!);
    }


    public async Task<Workspace?> SelectFirst(long userId)
    {
        if (await Memberships(userId).FirstAsync() is not { } membership)
        {
            SelectedWorkspace.Unset();
            return null;
        }

        var workspace = membership.WorkspaceRelation.Value!;
        SelectedWorkspace.Set(workspace.Id);
        return workspace;
    }


    // null when the user is not a member of this workspace
    public async Task<Workspace?> Select(long userId, long workspaceId)
    {
        if (!await IsMember(userId, workspaceId))
            return null;

        SelectedWorkspace.Set(workspaceId);
        return await Workspace.FindAsync(workspaceId);
    }


    // The selected workspace, or the first one found when the user no longer belongs to it
    public async Task<Workspace?> Current(long userId) =>
        SelectedWorkspace.Get() is { } selected && await IsMember(userId, selected)
            ? await Workspace.FindAsync(selected)
            : await SelectFirst(userId);


    static Query<Row> IdsOf(string table, long workspace) =>
        Query.Select(table)
            .SelectField("id", table)
            .Where("workspace", workspace, table: table);


    static Query<WorkspaceMember> Memberships(long userId) =>
        WorkspaceMember.Select("_workspace")
            .Where("user", userId)
            .Order("id", "ASC");
}
