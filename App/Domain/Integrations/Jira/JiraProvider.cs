using System.Text.Json;

namespace App.Domain.Integrations.Jira;

public sealed class JiraProvider(JiraClient client)
{
    const int PageLength = 100;
    const string Fields = "summary,status,issuetype,priority,project,sprint,assignee,subtasks";
    const string ContentFields = Fields + ",description,assignee,reporter,labels,comment,attachment";
    const int ContentComments = 20;
    const string WorkedFields = "summary,status,issuetype,project,created,resolutiondate";

    static readonly IReadOnlyDictionary<string, string> Categories = new Dictionary<string, string>
    {
        ["new"] = JiraIssueData.CategoryTodo,
        ["indeterminate"] = JiraIssueData.CategoryInProgress,
        ["done"] = JiraIssueData.CategoryDone,
    };


    // The unfinished issues of a board, narrowed by `jql`, without those in `excludedStatusIds`
    public async Task<IReadOnlyList<JiraIssueData>> BoardIssues(
        long board,
        string? jql = null,
        IReadOnlyList<string>? excludedStatusIds = null)
    {
        var path = $"/rest/agile/1.0/board/{board}/issue";
        // Status ids come from the configuration of the board, they are numbers: nothing else may enter the query
        var ids = (excludedStatusIds ?? []).Where(IsNumber).ToList();
        var exclusion = ids.Count == 0 ? "" : $" AND status NOT IN ({string.Join(", ", ids)})";
        var filter = jql is null ? "" : $"({jql}) AND ";
        var parameters = new Dictionary<string, string>
        {
            ["jql"] = $"{filter}statusCategory != Done{exclusion} ORDER BY updated DESC",
            ["fields"] = Fields,
            ["maxResults"] = PageLength.ToString(),
        };

        var issues = new List<JsonElement>();
        var startAt = 0L;
        while (true)
        {
            parameters["startAt"] = startAt.ToString();
            var page = await client.Read(path, parameters)
                       ?? throw new InvalidOperationException($"Jira does not know the board {board}");
            var values = page.Items("issues").ToList();
            issues.AddRange(values);

            startAt += values.Count;
            if (values.Count == 0 || startAt >= (page.Number("total") ?? 0))
                break;
        }

        var assignees = await SubtaskAssignees(
        [
            .. issues.SelectMany(issue => issue.Items("fields", "subtasks")).Select(subtask => subtask.Text("id") ?? "")
        ]);
        return [.. issues.Select(issue => ToData(issue, assignees))];
    }


    // The assignee field of each subtask, by subtask id: Jira gives the subtasks of an issue without it
    async Task<Dictionary<string, JsonElement?>> SubtaskAssignees(IReadOnlyList<string> ids)
    {
        var assignees = new Dictionary<string, JsonElement?>();
        // Issue ids come from Jira, they are numbers: nothing else may enter the query
        foreach (var chunk in ids.Distinct()
                     .Where(IsNumber)
                     .Chunk(PageLength))
        {
            var page = await client.Read(
                "/rest/api/3/search/jql",
                new Dictionary<string, string>
                {
                    ["jql"] = $"id IN ({string.Join(", ", chunk)})",
                    ["fields"] = "assignee",
                    ["maxResults"] = PageLength.ToString(),
                });
            foreach (var issue in page?.Items("issues") ?? [])
                assignees[issue.Text("id") ?? ""] = issue.At("fields", "assignee");
        }

        return assignees;
    }


    // The issues the account of the token was assigned to during [start, end[, and whose status changed during it, with
    // every status change Jira kept. `start` and `end` are in the timezone the account reads them in
    public async Task<JiraWorkedIssues> WorkedIssues(DateTime start, DateTime end)
    {
        // Formatted from dates: nothing else enters the query. DURING includes its last minute
        var period = $"(\"{start:yyyy/MM/dd HH:mm}\", \"{end.AddMinutes(-1):yyyy/MM/dd HH:mm}\")";
        var page = await client.Read(
            "/rest/api/3/search/jql",
            new Dictionary<string, string>
            {
                ["jql"] =
                    $"assignee WAS currentUser() DURING {period} AND status CHANGED DURING {period} ORDER BY updated DESC",
                ["fields"] = WorkedFields,
                ["expand"] = "changelog",
                ["maxResults"] = PageLength.ToString(),
            });

        return new JiraWorkedIssues(
            [.. page?.Items("issues").Select(ToWorkedIssue) ?? []],
            page is { } read && read.At("isLast") is { ValueKind: JsonValueKind.False });
    }


    // The category of every status of the site, by status id
    public async Task<IReadOnlyDictionary<string, string>> StatusCategories()
    {
        var statuses = await client.Read("/rest/api/3/status");
        var categories = new Dictionary<string, string>();
        if (statuses is { ValueKind: JsonValueKind.Array } all)
            foreach (var status in all.EnumerateArray())
                categories[status.Text("id") ?? ""] = Category(status.Text("statusCategory", "key"));

        return categories;
    }


    public async Task<JiraUser> Myself() =>
        await client.Read("/rest/api/3/myself") is { } user
            ? ToUser(user)
            : throw new InvalidOperationException("Jira does not know the account of this token");


    public async Task<IReadOnlyList<JiraColumn>> BoardColumns(long board)
    {
        var configuration = await client.Read($"/rest/agile/1.0/board/{board}/configuration")
                            ?? throw new InvalidOperationException($"Jira does not know the board {board}");

        return
        [
            .. configuration.Items("columnConfig", "columns")
                .Select(column => new JiraColumn(
                    column.Text("name") ?? "",
                    [.. column.Items("statuses").Select(status => status.Text("id") ?? "")]))
        ];
    }


    public async Task<string> BoardName(long board) =>
        (await client.Read($"/rest/agile/1.0/board/{board}")
         ?? throw new InvalidOperationException($"Jira does not know the board {board}")).Text("name") ?? "";


    // The agile API, unlike /rest/api/3, gives the sprint as a named field
    public async Task<JiraIssueData?> Issue(string key) =>
        await client.Read(
            $"/rest/agile/1.0/issue/{Uri.EscapeDataString(key)}",
            new Dictionary<string, string> { ["fields"] = Fields }) is { } issue
            ? ToData(issue)
            : null;


    public async Task<JiraIssueContent?> IssueContent(string key)
    {
        if (await client.Read(
                $"/rest/agile/1.0/issue/{Uri.EscapeDataString(key)}",
                new Dictionary<string, string> { ["fields"] = ContentFields }) is not { } issue)
            return null;

        // API v2 gives the description and the comments as wiki text, v3 and the agile API as an ADF document
        var text = (await client.Read(
            $"/rest/api/2/issue/{Uri.EscapeDataString(key)}",
            new Dictionary<string, string> { ["fields"] = "description,comment" }))?.At("fields");
        var comments = text?.Items("comment", "comments").ToList() ?? [];

        return new JiraIssueContent(
            ToData(issue),
            text?.Text("description") ?? "",
            issue.Text("fields", "assignee", "displayName"),
            issue.Text("fields", "reporter", "displayName"),
            [.. issue.Items("fields", "labels").Select(label => label.GetString() ?? "")],
            [
                .. comments.TakeLast(ContentComments)
                    .Select(comment => new JiraComment(
                        comment.Text("author", "displayName") ?? "",
                        comment.Text("created") ?? "",
                        comment.Text("body") ?? ""))
            ],
            [.. issue.Items("fields", "attachment").Select(ToAttachment)]);
    }


    public async Task<JiraAttachment?> Attachment(string id) =>
        await client.Read($"/rest/api/3/attachment/{Uri.EscapeDataString(id)}") is { } attachment
            ? ToAttachment(attachment)
            : null;


    public Task<byte[]> AttachmentContent(string id) =>
        client.ReadBytes($"/rest/api/3/attachment/content/{Uri.EscapeDataString(id)}");


    public async Task<IReadOnlyList<JiraTransition>> Transitions(string key)
    {
        var transitions = await client.Read($"/rest/api/3/issue/{Uri.EscapeDataString(key)}/transitions");

        return
        [
            .. transitions?.Items("transitions")
                .Select(transition => new JiraTransition(
                    transition.Text("id") ?? "",
                    transition.Text("name") ?? "",
                    transition.Text("to", "id") ?? "",
                    transition.Text("to", "name") ?? "",
                    Category(transition.Text("to", "statusCategory", "key")))) ?? []
        ];
    }


    // Jira's refusal, null once applied
    public async Task<string?> Transition(string key, string transitionId)
    {
        var path = $"/rest/api/3/issue/{Uri.EscapeDataString(key)}/transitions";
        var (status, body) = await client.Post(path, new { transition = new { id = transitionId } });

        if (status is >= 200 and < 300)
            return null;
        if (status is not (400 or 409))
            throw new InvalidOperationException(JiraClient.DescribeFailure(status, path));

        var messages = new List<string>();
        if (body is { } answer)
        {
            messages.AddRange(answer.Items("errorMessages").Select(message => message.ToString()));
            if (answer.At("errors") is { ValueKind: JsonValueKind.Object } errors)
                messages.AddRange(errors.EnumerateObject().Select(error => error.Value.ToString()));
        }

        return messages.Count == 0 ? JiraClient.DescribeFailure(status, path) : string.Join(" ", messages);
    }


    JiraWorkedIssue ToWorkedIssue(JsonElement issue)
    {
        var key = issue.Text("key") ?? "";
        var changes = new List<JiraStatusChange>();
        foreach (var history in issue.Items("changelog", "histories"))
        {
            if (history.Moment("created") is not { } at)
                continue;

            changes.AddRange(
                history.Items("items")
                    .Where(item => item.Text("field") == "status")
                    .Select(item => new JiraStatusChange(
                        at,
                        item.Text("fromString"),
                        item.Text("toString"),
                        item.Text("from"),
                        item.Text("to"))));
        }

        return new JiraWorkedIssue(
            key,
            issue.Text("fields", "summary") ?? "",
            UrlOf(key),
            issue.Text("fields", "project", "name") ?? "",
            issue.Text("fields", "issuetype", "name") ?? "",
            issue.Text("fields", "status", "id") ?? "",
            issue.Text("fields", "status", "name") ?? "",
            Category(issue.Text("fields", "status", "statusCategory", "key")),
            issue.Moment("fields", "created"),
            issue.Moment("fields", "resolutiondate"),
            [.. changes.OrderBy(change => change.At)]);
    }


    JiraIssueData ToData(JsonElement issue) => ToData(issue, new Dictionary<string, JsonElement?>());


    JiraIssueData ToData(
        JsonElement issue,
        IReadOnlyDictionary<string, JsonElement?> subtaskAssignees,
        JsonElement? parentFields = null)
    {
        var key = issue.Text("key") ?? "";
        var id = issue.Text("id") ?? "";

        // Jira gives a subtask without its project, sprint nor assignee: it is in the sprint of its parent, its assignee
        // is read apart
        JsonElement? Field(string name) =>
            parentFields is { } parent
                ? name == "assignee" ? subtaskAssignees.GetValueOrDefault(id) : parent.At(name)
                : issue.At("fields", name);

        var sprint = Field("sprint");
        var assignee = Field("assignee");

        return new JiraIssueData(
            id,
            key,
            issue.Text("fields", "summary") ?? "",
            UrlOf(key),
            Field("project")?.Text("name") ?? "",
            issue.Text("fields", "issuetype", "name") ?? "",
            issue.Text("fields", "priority", "name"),
            issue.Text("fields", "status", "id") ?? "",
            issue.Text("fields", "status", "name") ?? "",
            Category(issue.Text("fields", "status", "statusCategory", "key")),
            sprint is { } readSprint && readSprint.Text("id") is { } sprintId
                ? new JiraSprint(sprintId, readSprint.Text("name") ?? "", readSprint.Text("state") ?? "")
                : null,
            assignee is { } readAssignee && readAssignee.Has("accountId") ? ToUser(readAssignee) : null,
            parentFields is null && issue.At("fields") is { } fields
                ? [.. issue.Items("fields", "subtasks").Select(subtask => ToData(subtask, subtaskAssignees, fields))]
                : []);
    }


    static JiraAttachment ToAttachment(JsonElement attachment) =>
        new(
            attachment.Text("id") ?? "",
            attachment.Text("filename") ?? "",
            attachment.Text("mimeType") ?? "application/octet-stream",
            attachment.Number("size") ?? 0,
            attachment.Text("created") ?? "",
            attachment.Text("author", "displayName"));


    static JiraUser ToUser(JsonElement user) =>
        new(
            user.Text("accountId") ?? "",
            user.Text("displayName") ?? "",
            user.Text("avatarUrls", "24x24"));


    string UrlOf(string key) => $"{client.Site}/browse/{Uri.EscapeDataString(key)}";


    // Jira also has an `undefined` category, for the statuses no one classified
    static string Category(string? jiraCategory) =>
        jiraCategory is not null && Categories.TryGetValue(jiraCategory, out var category)
            ? category
            : JiraIssueData.CategoryTodo;


    static bool IsNumber(string id) => id.Length > 0 && id.All(char.IsAsciiDigit);
}
