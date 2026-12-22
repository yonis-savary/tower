namespace App.Domain.Integrations;

// What a forge driver must answer. Failures are thrown: a sync must not change anything then
public interface IPullRequestProvider
{
    // The open pull requests of the account behind the integration
    Task<IReadOnlyList<PullRequestData>> OpenPullRequests();


    // Null when it does not exist anymore
    Task<PullRequestData?> PullRequest(string repository, string externalId);


    Task<PullRequestContent?> PullRequestContent(string repository, string externalId);


    // Any pull request of a repository the account can read, the most recently updated first. `branch` is its source
    // branch, `state` one of PullRequestData.States. Null when the repository is unknown
    Task<IReadOnlyList<PullRequestData>?> SearchPullRequests(
        string repository,
        string? branch,
        string state,
        int limit);


    // Its unified diff, from the point where its source branch left the target one
    Task<string?> PullRequestDiff(string repository, string externalId);


    // `targetBranch` null for the main branch of the repository
    Task<PullRequestOutcome<PullRequestContent>> CreatePullRequest(
        string repository,
        string title,
        string sourceBranch,
        string? targetBranch,
        string description,
        bool draft);


    Task<PullRequestOutcome<PullRequestData>> MarkPullRequestReady(string repository, string externalId);


    // Refused unless the account of the integration opened the pull request
    Task<PullRequestOutcome<PullRequestContent>> UpdatePullRequestDescription(
        string repository,
        string externalId,
        string description);


    // `parent` is the comment answered, its thread then gives the file and the line; `path` the file of an inline
    // comment, `line` its line in the new version of the file
    Task<PullRequestOutcome<PullRequestComment>> CommentPullRequest(
        string repository,
        string externalId,
        string body,
        string? parent,
        string? path,
        long? line);


    // `comment` is the first comment of the thread. Null once it is resolved or reopened
    Task<PullRequestRefusal?> ResolveThread(string repository, string externalId, string comment, bool resolved);


    // One of PullRequestData.Pipeline*
    Task<string> PipelineStatus(string repository, string externalId);
}
