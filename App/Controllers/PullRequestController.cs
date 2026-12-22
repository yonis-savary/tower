using System.Text;
using App.Domain.Integrations;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Integrations;
using App.Requests.Rules;
using App.Resources;
using Cube.Data.Sql;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class PullRequestController(
    Authentication authentication,
    PullRequestService pullRequests,
    PullRequestResource resource,
    PullRequestApprovalResource approvalResource) : Controller
{
    // A repository slug, without its owner: never a path out of it
    const string Repository = "{[A-Za-z0-9_-][A-Za-z0-9._-]*:repository}";

    const string RepositoryRule =
        "`repository` is its slug, without the account of the forge (`api` for `team/api`). `source` names the forge, `bitbucket` or `github`: needed only when the workspace has both.";

    const string SeveralForges =
        """{"error": "This workspace has several forges: give source, one of bitbucket, github"}""";

    // About 70 000 tokens: more would fill the context of an agent
    const int MaxDiffBytes = 256 * 1024;

    const string Summary =
        "\"id\": 4, \"number\": \"12\", \"repository\": \"team/api\", \"url\": \"https://bitbucket.org/team/api/pull-requests/12\", \"title\": \"Add login\", \"author\": \"Alice\", \"state\": \"open\", \"draft\": false, \"source_branch\": \"login\", \"target_branch\": \"main\"";

    const string Comment =
        """{"id": "301", "parent": null, "author": "Bob", "created": "2026-11-10T10:00:00.000000+00:00", "body": "Rename this", "path": "src/Login.php", "line": 42, "resolved": false}""";

    const string ContentExample = "{" + Summary
                                      + """, "description": "## Context", "files": [{"path": "src/Login.php", "previous_path": null, "status": "modified", "lines_added": 12, "lines_removed": 3}], "comments": ["""
                                      + Comment + "]}";


    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/pull-requests", List),
                Route.Get("/pull-requests/approvals", Approvals),
                Route.Get("/pull-requests/{int:pullRequest}", Read),
                Route.Get($"/repositories/{Repository}/pull-requests", Search),
                Route.Post($"/repositories/{Repository}/pull-requests", Create),
                Route.Get($"/repositories/{Repository}/pull-requests/{{int:number}}", ReadInRepository),
                Route.Put($"/repositories/{Repository}/pull-requests/{{int:number}}/ready", MarkReady),
                Route.Put($"/repositories/{Repository}/pull-requests/{{int:number}}/description", UpdateDescription),
                Route.Get($"/repositories/{Repository}/pull-requests/{{int:number}}/diff", Diff),
                Route.Post($"/repositories/{Repository}/pull-requests/{{int:number}}/comments", CommentPullRequest),
                Route.Put(
                    $"/repositories/{Repository}/pull-requests/{{int:number}}/comments/{{int:comment}}/resolution",
                    ResolveThread),
            ]);


    [Endpoint(
        "List pull requests",
        Description = "The open and recently closed pull requests of the current workspace",
        OperationId = "listPullRequests")]
    [ResourceResponse(
        typeof(PullRequestResource),
        IsArray = true,
        Description = "The stored pull requests")]
    [McpTool("list_pull_requests")]
    public async Task<object> List(Request request)
    {
        var rows = await PullRequest.Select()
            .Where("workspace", await CurrentWorkspaceId())
            .Order("id", "DESC")
            .ToBunchAsync();

        return resource.Of(rows);
    }


    [Endpoint(
        "List pull request approvals",
        Description = "The reviewers of every stored pull request of the current workspace",
        OperationId = "listPullRequestApprovals")]
    [ResourceResponse(
        typeof(PullRequestApprovalResource),
        IsArray = true,
        Description = "The reviewers")]
    public async Task<object> Approvals(Request request)
    {
        var pullRequestsOfWorkspace = Query.Select("pull_request")
            .SelectField("id", "pull_request")
            .Where("workspace", await CurrentWorkspaceId(), table: "pull_request");
        var rows = await PullRequestApprovals.Select()
            .Where("pull_request", pullRequestsOfWorkspace, "IN")
            .ToBunchAsync();

        return approvalResource.Of(rows);
    }


    [Endpoint(
        "Read pull request",
        Description = "Reads a stored pull request (its `id` from listPullRequests) from its forge, as readRepositoryPullRequest does",
        OperationId = "readPullRequest")]
    [RawResponse(
        Json = ContentExample,
        Description = "The pull request")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "Not stored in the current workspace, or the forge does not know it anymore")]
    [McpTool("get_pull_request")]
    public async Task<object> Read(ReadPullRequestRequest request, long pullRequest)
    {
        var found = await pullRequests.Find(await CurrentWorkspaceId(), pullRequest);
        var content = found is null ? null : await pullRequests.Content(found);

        return content is null
            ? PullRequestNotFound()
            : await pullRequests.ContentPayload(found!.Integration, content, request.Unresolved());
    }


    [Endpoint(
        "Search repository pull requests",
        Description = "Lists the pull requests of a repository of the forge, read from it: anyone's, followed by Tower or not, the most recently updated first. "
            + RepositoryRule
            + " Find the pull request of a branch with `branch` (its source branch); `state` defaults to `open`, `limit` to 20. `id` is the id of listPullRequests when Tower follows it, else null",
        OperationId = "searchRepositoryPullRequests")]
    [RawResponse(
        Json = "[{" + Summary + """, "comment_count": 3, "reviewers": [{"name": "Alice", "status": "pending"}]}]""",
        Description = "The pull requests")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Repository not found"}""",
        Description = "No such forge integration, or no such repository the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = SeveralForges,
        Description = "Several forges and no `source`, or an invalid field")]
    [McpTool("search_repository_pull_requests")]
    public async Task<object> Search(SearchPullRequestsRequest request, string repository)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var found = await pullRequests.Search(
            forge,
            repository,
            request.Validated<string?>("branch"),
            request.Validated<string?>("state") ?? PullRequestData.StateOpen,
            (int)(request.Validated<long?>("limit") ?? SearchPullRequestsRequest.DefaultLimit));

        return found is null
            ? Response.Json(new { error = "Repository not found" }, StatusCode.NotFound)
            : await pullRequests.SearchPayload(forge.Id, found);
    }


    [Endpoint(
        "Read repository pull request",
        Description = "Reads any pull request of a repository of the forge by its number, followed by Tower or not, to review it: its description in Markdown, the files it changes (`files`, with their added and removed lines, null when the token cannot read the repository), and its comments in Markdown, oldest first. A reply carries the id of the comment it answers in `parent`, an inline comment its file in `path` and its line in `line` (null for a general comment), and `resolved` tells whether its thread is resolved. Narrow to the threads still open with `unresolved`. "
            + RepositoryRule,
        OperationId = "readRepositoryPullRequest")]
    [RawResponse(
        Json = ContentExample,
        Description = "The pull request")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, or no such pull request the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = SeveralForges,
        Description = "Several forges and no `source`, or an invalid field")]
    [McpTool("get_repository_pull_request")]
    public async Task<object> ReadInRepository(ReadPullRequestRequest request, string repository, long number)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var content = await pullRequests.RepositoryContent(forge, repository, number.ToString());
        return content is null
            ? PullRequestNotFound()
            : await pullRequests.ContentPayload(forge.Id, content, request.Unresolved());
    }


    [Endpoint(
        "Read pull request diff",
        Description = "The unified diff of a pull request of a repository of the forge, as text, from the point where its source branch left the target one. "
            + RepositoryRule
            + " Over 256 KiB, narrow with `path`: a file, or a directory for every file under it (see `files` of readRepositoryPullRequest)",
        OperationId = "readPullRequestDiff")]
    [RawResponse(
        MimeType = "text/plain",
        Description = "The unified diff")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, no such pull request the account can read, or no change at `path`")]
    [RawResponse(
        Status = StatusCode.ContentTooLarge,
        Json = """{"error": "Diff too large"}""",
        Description = "Over 256 KiB: narrow with `path`")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = SeveralForges,
        Description = "Several forges and no `source`, or an invalid field")]
    [McpTool("get_pull_request_diff")]
    public async Task<Response> Diff(PullRequestDiffRequest request, string repository, long number)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var path = request.Validated<string?>("path");
        var diff = await pullRequests.Diff(forge, repository, number.ToString(), path);
        if (diff is null)
            return PullRequestNotFound();
        if (diff == "")
            return Response.Json(new { error = $"No change at {path}" }, StatusCode.NotFound);

        var bytes = Encoding.UTF8.GetByteCount(diff);
        return bytes > MaxDiffBytes
            ? Response.Json(
                new
                {
                    error =
                        $"Diff too large: {bytes} bytes, {MaxDiffBytes} at most. Narrow with path, a file or a directory",
                },
                StatusCode.ContentTooLarge)
            : Response.Text(diff);
    }


    [Endpoint(
        "Create pull request",
        Description = "Opens a pull request in a repository of the forge, with the account of the integration (its token needs the write permission on pull requests), as a draft unless `draft` is false: markPullRequestReady takes it out of draft later. `source_branch` must already be pushed; `target_branch` defaults to the main branch of the repository, `description` is Markdown. Tower follows it right away, like every pull request of the account. Answers it as readRepositoryPullRequest does. "
            + RepositoryRule,
        OperationId = "createPullRequest")]
    [RawResponse(
        Status = StatusCode.Created,
        Json = ContentExample,
        Description = "The opened pull request")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Repository not found"}""",
        Description = "No such forge integration, or no such repository the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "There are no changes to be pulled"}""",
        Description = "The forge refused it, for example an unknown or unpushed branch, a branch without change, or a token without the write permission; or several forges and no `source`")]
    [McpTool("create_pull_request", write: true)]
    public async Task<Response> Create(CreatePullRequestRequest request, string repository)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var created = await pullRequests.Create(
            forge,
            CurrentUserId(authentication),
            repository,
            request.Validated<string>("title")!,
            request.Validated<string>("source_branch")!,
            request.Validated<string?>("target_branch"),
            request.Validated<string?>("description") ?? "",
            request.Validated<bool?>("draft") ?? true);

        return created.Value is { } content
            ? Response.Json(await pullRequests.ContentPayload(forge.Id, content), StatusCode.Created)
            : Refused(created.Refusal!);
    }


    [Endpoint(
        "Mark pull request ready",
        Description = "Takes a draft pull request of a repository of the forge out of draft, so that its reviewers are asked. Needs the write permission on pull requests, like createPullRequest. Answers it as searchRepositoryPullRequests lists it. "
            + RepositoryRule,
        OperationId = "markPullRequestReady")]
    [RawResponse(
        Json = "{" + Summary + """, "comment_count": 0, "reviewers": []}""",
        Description = "The pull request out of draft")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, or no such pull request the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Your credentials lack one or more required privilege scopes."}""",
        Description = "The forge refused it, for example a token without the write permission or a closed pull request; or several forges and no `source`")]
    [McpTool("mark_pull_request_ready", write: true)]
    public async Task<Response> MarkReady(MarkPullRequestReadyRequest request, string repository, long number)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var marked = await pullRequests.MarkReady(forge, CurrentUserId(authentication), repository, number.ToString());
        return marked.Value is { } ready
            ? Response.Json((await pullRequests.SearchPayload(forge.Id, [ready]))[0])
            : Refused(marked.Refusal!);
    }


    [Endpoint(
        "Update pull request description",
        Description = "Replaces the whole description, in Markdown, of a pull request of a repository of the forge opened by the account of the integration: the pull requests of others are refused, whatever the permissions of the token. Read the current description with readRepositoryPullRequest first. Needs the write permission on pull requests, like createPullRequest. Answers it as readRepositoryPullRequest does. "
            + RepositoryRule,
        OperationId = "updatePullRequestDescription")]
    [RawResponse(
        Json = ContentExample,
        Description = "The pull request with its new description")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, or no such pull request the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "This pull request was opened by Bob, not by the account of the integration: only its own pull requests can be changed"}""",
        Description = "A pull request of someone else, or the forge refused it, for example a token without the write permission; or several forges and no `source`")]
    [McpTool("update_pull_request_description", write: true)]
    public async Task<Response> UpdateDescription(
        UpdatePullRequestDescriptionRequest request,
        string repository,
        long number)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var updated = await pullRequests.UpdateDescription(
            forge,
            repository,
            number.ToString(),
            request.Validated<string>("description")!);
        return updated.Value is { } content
            ? Response.Json(await pullRequests.ContentPayload(forge.Id, content))
            : Refused(updated.Refusal!);
    }


    [Endpoint(
        "Comment pull request",
        Description = "Posts a comment in Markdown on a pull request of a repository of the forge, with the account of the integration (its token needs the write permission on pull requests). Answer a comment with `parent`, its id from readRepositoryPullRequest: the reply joins its thread, at its file and line (on GitHub, only a comment on a file starts a thread). Otherwise give `path` for a comment on a file, and `line` for one of its lines in the new version, or neither for a general comment. "
            + RepositoryRule,
        OperationId = "commentPullRequest")]
    [RawResponse(
        Status = StatusCode.Created,
        Json = Comment,
        Description = "The posted comment")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, or no such pull request or parent comment the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Your credentials lack one or more required privilege scopes."}""",
        Description = "The forge refused the comment, for example a token without the write permission or a line out of the diff; or several forges and no `source`")]
    [McpTool("comment_pull_request", write: true)]
    public async Task<Response> CommentPullRequest(CommentPullRequestRequest request, string repository, long number)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var posted = await pullRequests.Comment(
            forge,
            CurrentUserId(authentication),
            repository,
            number.ToString(),
            request.Validated<string>("body")!,
            request.Validated<string?>("parent"),
            request.Validated<string?>("path"),
            request.Validated<long?>("line"));

        return posted.Value is { } comment
            ? Response.Json(PullRequestService.CommentPayload(comment), StatusCode.Created)
            : Refused(posted.Refusal!);
    }


    [Endpoint(
        "Resolve pull request thread",
        Description = "Resolves a thread of comments of a pull request of a repository of the forge, or reopens it with `resolved` false. `comment` is the id of the first comment of the thread, the one whose `parent` is null in readRepositoryPullRequest (on GitHub, a comment on a file: a general comment has no thread). Needs the write permission on pull requests, like commentPullRequest. "
            + RepositoryRule,
        OperationId = "resolvePullRequestThread")]
    [RawResponse(
        Json = """{"comment": "301", "resolved": true}""",
        Description = "The thread in its new state")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Pull request not found"}""",
        Description = "No such forge integration, or no such pull request or thread the account can read")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Comment is already resolved."}""",
        Description = "The forge refused, for example a thread already in that state or a reply instead of the first comment; or several forges and no `source`")]
    [McpTool("resolve_pull_request_thread", write: true)]
    public async Task<Response> ResolveThread(
        ResolvePullRequestThreadRequest request,
        string repository,
        long number,
        long comment)
    {
        var choice = await Forge(request);
        if (choice.Value is not { } forge)
            return Refused(choice.Refusal!);

        var resolved = request.Validated<bool>("resolved");
        var refusal = await pullRequests.ResolveThread(
            forge,
            repository,
            number.ToString(),
            comment.ToString(),
            resolved);

        return refusal is null
            ? Response.Json(
                new
                {
                    comment = comment.ToString(),
                    resolved,
                })
            : Refused(refusal);
    }


    async Task<PullRequestOutcome<Integration>> Forge(Request request) =>
        await pullRequests.Forge(await CurrentWorkspaceId(), request.Validated<string?>(ForgeSource.Key));


    static Response Refused(PullRequestRefusal refusal) =>
        Response.Json(
            new { error = refusal.Message },
            refusal.NotFound ? StatusCode.NotFound : StatusCode.UnprocessableContent);


    static Response PullRequestNotFound() =>
        Response.Json(
            new { error = "Pull request not found" },
            StatusCode.NotFound);
}
