using App.Domain.Tasks;

namespace App.Domain.Integrations.Jira;

public sealed record JiraSprint(string Id, string Name, string State);

public sealed record JiraUser(string AccountId, string Name, string? Avatar);

// An issue as Tower stores it. The subtasks Jira gives with their parent come with the project and the sprint of it
public sealed record JiraIssueData(
    string ExternalId,
    string Key,
    string Summary,
    string Url,
    string Project,
    string IssueType,
    string? Priority,
    string StatusId,
    string Status,
    string StatusCategory,
    JiraSprint? Sprint,
    JiraUser? Assignee,
    IReadOnlyList<JiraIssueData> Subtasks)
{
    public const string CategoryTodo = TimelineSpan.Todo;
    public const string CategoryInProgress = TimelineSpan.InProgress;
    public const string CategoryDone = TimelineSpan.Done;
    public static readonly IReadOnlyList<string> Categories = [CategoryTodo, CategoryInProgress, CategoryDone];
}

public sealed record JiraColumn(string Name, IReadOnlyList<string> StatusIds);

public sealed record JiraTransition(string Id, string Name, string StatusId, string Status, string StatusCategory);

public sealed record JiraAttachment(
    string Id,
    string Filename,
    string MimeType,
    long Size,
    string Created,
    string? Author);

public sealed record JiraComment(string Author, string Created, string Body);

// Read from Jira on demand: the stored issue has neither its description nor its comments
public sealed record JiraIssueContent(
    JiraIssueData Issue,
    string Description,
    string? Assignee,
    string? Reporter,
    IReadOnlyList<string> Labels,
    IReadOnlyList<JiraComment> Comments,
    IReadOnlyList<JiraAttachment> Attachments);

public sealed record JiraStatusChange(DateTime At, string? From, string? To, string? FromId, string? ToId);

// An issue the account of the token worked on during a period. `Changes` are every status change Jira kept, oldest first
public sealed record JiraWorkedIssue(
    string Key,
    string Summary,
    string Url,
    string Project,
    string IssueType,
    string StatusId,
    string Status,
    string StatusCategory,
    DateTime? Created,
    DateTime? Resolved,
    IReadOnlyList<JiraStatusChange> Changes);

// Truncated beyond one page, the most recently updated kept
public sealed record JiraWorkedIssues(IReadOnlyList<JiraWorkedIssue> Issues, bool Truncated);

public sealed record JiraProfileReading(
    string BoardName,
    IReadOnlyList<JiraColumn> Columns,
    IReadOnlyList<string> DoneStatuses,
    IReadOnlyList<JiraIssueData> Issues);

public interface IJiraIssueChangeDetector
{
    IReadOnlyList<IntegrationChange> Detect(JiraIssueData before, JiraIssueData after);
}
