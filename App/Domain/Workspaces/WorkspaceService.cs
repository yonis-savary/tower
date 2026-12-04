using App.Domain.AccessKeys;
using App.Domain.Histories;
using App.Domain.LiveHandlers;
using App.Models;
using Cube.Data;
using Cube.Data.Models;
using Cube.Data.Sql;

namespace App.Domain.Workspaces;

public sealed class WorkspaceService(Database database, AccessKeyService keys, LiveHandlerService liveHandlers)
{
    public static readonly IReadOnlyList<string> Sections = ["tasks", "jira", "merge_requests", "events", "automation", "documentation", "agenda"];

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

    public Task<Workspace> Create(long userId, string name) => database.TransactionAsync(async transaction =>
    {
        var workspace = await new Workspace { Name = name, Author = userId }.SaveAsync(transaction);
        await new WorkspaceMember { Workspace = workspace.Id, User = userId }.SaveAsync(transaction);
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
        if (await User.FindWhereAsync(new Dictionary<string, object?> { ["email"] = email }) is not { DisabledAt: null } user)
            return null;

        if (!await IsMember(user.Id, workspace.Id))
            await new WorkspaceMember { Workspace = workspace.Id, User = user.Id }.SaveAsync();

        return user;
    }

    // false when the user is its last member: a workspace is deleted, never left empty
    public async Task<bool> RemoveMember(Workspace workspace, long userId)
    {
        if (await WorkspaceMember.Select().Where("workspace", workspace.Id).CountAsync() <= 1)
            return false;

        var ofTheMember = new Dictionary<string, object?> { ["workspace"] = workspace.Id, ["user"] = userId };
        await WorkspaceMember.DeleteWhereAsync(ofTheMember);
        // The devices they set up would keep receiving every event of the workspace
        foreach (var key in await keys.CreatedBy(workspace.Id, userId))
            await keys.Revoke(key);
        // What they asked to be notified of here is theirs only
        await NotificationRule.DeleteWhereAsync(ofTheMember);
        await liveHandlers.DeleteAllOf(workspace.Id, userId);
        await PushSubscription.DeleteWhereAsync(ofTheMember);
        await AgendaItemParticipant.Delete()
            .Where("user", userId)
            .Where("item", IdsOf(AgendaItem.Table, workspace.Id), "IN")
            .ExecuteAsync();

        return true;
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
        WorkspaceMember.ExistsWhereAsync(new Dictionary<string, object?> { ["user"] = userId, ["workspace"] = workspaceId });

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
