namespace App.Domain.Integrations;

public sealed record PullRequestReviewer(string Name, string Status);

// A pull request as every forge driver must describe it, with Tower's own statuses. Reviewers are keyed by their
// external user id
public sealed record PullRequestData(
    string ExternalId,
    string Repository,
    string Title,
    string Author,
    string State,
    bool Draft,
    string SourceBranch,
    string TargetBranch,
    string SourceCommit,
    string Url,
    long CommentCount,
    IReadOnlyDictionary<string, PullRequestReviewer> Reviewers)
{
    public const string StateOpen = "open";
    public const string StateMerged = "merged";
    public const string StateDeclined = "declined";
    public const string StateSuperseded = "superseded";
    public static readonly IReadOnlyList<string> States = [StateOpen, StateMerged, StateDeclined, StateSuperseded];

    public const string PipelineNone = "none";
    public const string PipelinePending = "pending";
    public const string PipelineRunning = "running";
    public const string PipelineSuccess = "success";
    public const string PipelineFailed = "failed";

    public const string ReviewPending = "pending";
    public const string ReviewApproved = "approved";
    public const string ReviewChangesRequested = "changes_requested";
}

public sealed record PullRequestState(PullRequestData PullRequest, string Pipeline);

// A pull request read from its forge with what the stored state leaves out: its description and its comments, oldest
// first. `Files` is null when the forge refuses to list them
public sealed record PullRequestContent(
    PullRequestData PullRequest,
    string Description,
    IReadOnlyList<PullRequestComment> Comments,
    IReadOnlyList<PullRequestFile>? Files);

// `Parent` is the comment answered, null for the first comment of a thread; `Path` the file of an inline comment, null
// for a general one; `Line` its line in the new version of the file, else in the old one
public sealed record PullRequestComment(
    string Id,
    string? Parent,
    string Author,
    string Created,
    string Body,
    string? Path,
    long? Line,
    bool Resolved);

// `PreviousPath` is its path before a rename, null otherwise
public sealed record PullRequestFile(
    string Path,
    string? PreviousPath,
    string Status,
    long LinesAdded,
    long LinesRemoved)
{
    public const string StatusAdded = "added";
    public const string StatusRemoved = "removed";
    public const string StatusModified = "modified";
    public const string StatusRenamed = "renamed";
}

// Why a forge refused a change; `NotFound` when it does not know the pull request or the comment
public sealed record PullRequestRefusal(string Message, bool NotFound = false)
{
    public static PullRequestRefusal Missing(string message = "Pull request not found") => new(message, NotFound: true);


    public static PullRequestRefusal NotOwn(string author) =>
        new(
            $"This pull request was opened by {author}, not by the account of the integration: only its own pull requests can be changed");
}

// What a forge answers to a change: its result, or why it refused it
public sealed record PullRequestOutcome<T>(T? Value, PullRequestRefusal? Refusal) where T : class
{
    public static implicit operator PullRequestOutcome<T>(T value) => new(value, null);


    public static implicit operator PullRequestOutcome<T>(PullRequestRefusal refusal) => new(null, refusal);
}

public sealed record IntegrationChange(string Type, IReadOnlyDictionary<string, object?>? Details = null);
