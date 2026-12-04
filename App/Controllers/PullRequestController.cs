using System.Text;
using App.Domain.Integrations;
using App.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests;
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
    // A repository slug, without its workspace: never a path out of it
    const string Repository = "{[A-Za-z0-9_-][A-Za-z0-9._-]*:repository}";

    // About 70 000 tokens: more would fill the context of an agent
    const int MaxDiffBytes = 256 * 1024;

    const string Summary = "\"id\": 4, \"number\": \"12\", \"repository\": \"team/api\", \"url\": \"https://bitbucket.org/team/api/pull-requests/12\", \"title\": \"Add login\", \"author\": \"Alice\", \"state\": \"open\", \"draft\": false, \"source_branch\": \"login\", \"target_branch\": \"main\"";
    const string Comment = """{"id": "301", "parent": null, "author": "Bob", "created": "2026-11-10T10:00:00.000000+00:00", "body": "Rename this", "path": "src/Login.php", "line": 42, "resolved": false}""";
    const string ContentExample = "{" + Summary + """, "description": "## Context", "files": [{"path": "src/Login.php", "previous_path": null, "status": "modified", "lines_added": 12, "lines_removed": 3}], "comments": [""" + Comment + "]}";

    public override void Routes(Router router) =>
        router.Group("/api", [typeof(IsAuthenticated)], routes: [
            Route.Get("/pull-requests", List),
            Route.Get("/pull-requests/approvals", Approvals),
            Route.Get("/pull-requests/{int:pullRequest}", Read),
            Route.Get($"/repositories/{Repository}/pull-requests", Search),
            Route.Post($"/repositories/{Repository}/pull-requests", Create),
            Route.Get($"/repositories/{Repository}/pull-requests/{{int:number}}", ReadInRepository),
            Route.Put($"/repositories/{Repository}/pull-requests/{{int:number}}/ready", MarkReady),
            Route.Get($"/repositories/{Repository}/pull-requests/{{int:number}}/diff", Diff),
            Route.Post($"/repositories/{Repository}/pull-requests/{{int:number}}/comments", CommentPullRequest),
            Route.Put($"/repositories/{Repository}/pull-requests/{{int:number}}/comments/{{int:comment}}/resolution", ResolveThread),
        ]);

    [Endpoint("List pull requests", Description = "The open and recently closed pull requests of the current workspace", OperationId = "listPullRequests")]
    [ResourceResponse(typeof(PullRequestResource), IsArray = true, Description = "The stored pull requests")]
    [McpTool("list_pull_requests")]
    public async Task<object> List(Request request)
    {
        var rows = await PullRequest.Select()
            .Where("workspace", await CurrentWorkspaceId())
            .Order("id", "DESC")
            .ToBunchAsync();

        return resource.Of(rows);
    }

    [Endpoint("List pull request approvals", Description = "The reviewers of every stored pull request of the current workspace", OperationId = "listPullRequestApprovals")]
    [ResourceResponse(typeof(PullRequestApprovalResource), IsArray = true, Description = "The reviewers")]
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

    [Endpoint("Read pull request", Description = "Reads a stored pull request (its `id` from listPullRequests) from its forge, as readRepositoryPullRequest does", OperationId = "readPullRequest")]
    [RawResponse(Json = ContentExample, Description = "The pull request")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "Not stored in the current workspace, or the forge does not know it anymore")]
    [McpTool("get_pull_request")]
    public async Task<object> Read(ReadPullRequestRequest request, long pullRequest)
    {
        var workspace = await CurrentWorkspaceId();
        var found = await pullRequests.Find(workspace, pullRequest);
        var content = found is null ? null : await pullRequests.Content(found);

        return content is null ? PullRequestNotFound() : await pullRequests.ContentPayload(workspace, content, request.Unresolved());
    }

    [Endpoint("Search repository pull requests", Description = "Lists the pull requests of a repository of the Bitbucket workspace, read from Bitbucket: anyone's, followed by Tower or not, the most recently updated first. `repository` is its slug, without the workspace (`api` for `team/api`). Find the pull request of a branch with `branch` (its source branch); `state` defaults to `open`, `limit` to 20. `id` is the id of listPullRequests when Tower follows it, else null", OperationId = "searchRepositoryPullRequests")]
    [RawResponse(Json = "[{" + Summary + """, "comment_count": 3, "reviewers": [{"name": "Alice", "status": "pending"}]}]""", Description = "The pull requests")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Repository not found"}""", Description = "No Bitbucket integration, or no such repository the account can read")]
    [McpTool("search_repository_pull_requests")]
    public async Task<object> Search(SearchPullRequestsRequest request, string repository)
    {
        var workspace = await CurrentWorkspaceId();
        var found = await pullRequests.Search(
            workspace,
            repository,
            request.Validated<string?>("branch"),
            request.Validated<string?>("state") ?? PullRequestData.StateOpen,
            (int)(request.Validated<long?>("limit") ?? SearchPullRequestsRequest.DefaultLimit));

        return found is null
            ? Response.Json(new { error = "Repository not found" }, StatusCode.NotFound)
            : await pullRequests.SearchPayload(workspace, found);
    }

    [Endpoint("Read repository pull request", Description = "Reads any pull request of a repository of the Bitbucket workspace by its number, followed by Tower or not, to review it: its description in Markdown, the files it changes (`files`, with their added and removed lines, null when the Bitbucket token lacks the `read:repository` scope), and its comments in Markdown, oldest first. A reply carries the id of the comment it answers in `parent`, an inline comment its file in `path` and its line in `line` (null for a general comment), and `resolved` tells whether its thread is resolved. Narrow to the threads still open with `unresolved`. `repository` is its slug, without the workspace (`api` for `team/api`)", OperationId = "readRepositoryPullRequest")]
    [RawResponse(Json = ContentExample, Description = "The pull request")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "No Bitbucket integration, or no such pull request the account can read")]
    [McpTool("get_repository_pull_request")]
    public async Task<object> ReadInRepository(ReadPullRequestRequest request, string repository, long number)
    {
        var workspace = await CurrentWorkspaceId();
        var content = await pullRequests.RepositoryContent(workspace, repository, number.ToString());

        return content is null ? PullRequestNotFound() : await pullRequests.ContentPayload(workspace, content, request.Unresolved());
    }

    [Endpoint("Read pull request diff", Description = "The unified diff of a pull request of a repository of the Bitbucket workspace, as text, from the point where its source branch left the target one. `repository` is its slug, without the workspace (`api` for `team/api`). Over 256 KiB, narrow with `path`: a file, or a directory for every file under it (see `files` of readRepositoryPullRequest)", OperationId = "readPullRequestDiff")]
    [RawResponse(MimeType = "text/plain", Description = "The unified diff")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "No Bitbucket integration, no such pull request the account can read, or no change at `path`")]
    [RawResponse(Status = StatusCode.ContentTooLarge, Json = """{"error": "Diff too large"}""", Description = "Over 256 KiB: narrow with `path`")]
    [McpTool("get_pull_request_diff")]
    public async Task<Response> Diff(PullRequestDiffRequest request, string repository, long number)
    {
        var path = request.Validated<string?>("path");
        var diff = await pullRequests.Diff(await CurrentWorkspaceId(), repository, number.ToString(), path);
        if (diff is null)
            return PullRequestNotFound();
        if (diff == "")
            return Response.Json(new { error = $"No change at {path}" }, StatusCode.NotFound);

        var bytes = Encoding.UTF8.GetByteCount(diff);
        return bytes > MaxDiffBytes
            ? Response.Json(new { error = $"Diff too large: {bytes} bytes, {MaxDiffBytes} at most. Narrow with path, a file or a directory" }, StatusCode.ContentTooLarge)
            : Response.Text(diff);
    }

    [Endpoint("Create pull request", Description = "Opens a pull request in a repository of the Bitbucket workspace, with the Bitbucket account of the integration (its token needs the `write:pullrequest` scope), as a draft unless `draft` is false: markPullRequestReady takes it out of draft later. `source_branch` must already be pushed; `target_branch` defaults to the main branch of the repository, `description` is Markdown. Tower follows it right away, like every pull request of the account. Answers it as readRepositoryPullRequest does. `repository` is its slug, without the workspace (`api` for `team/api`)", OperationId = "createPullRequest")]
    [RawResponse(Status = StatusCode.Created, Json = ContentExample, Description = "The opened pull request")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Repository not found"}""", Description = "No Bitbucket integration, or no such repository the account can read")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "There are no changes to be pulled"}""", Description = "Bitbucket refused it, for example an unknown or unpushed branch, a branch without change, or a token without the write scope")]
    [McpTool("create_pull_request", write: true)]
    public async Task<Response> Create(CreatePullRequestRequest request, string repository)
    {
        var workspace = await CurrentWorkspaceId();
        var created = await pullRequests.Create(
            workspace,
            CurrentUserId(authentication),
            repository,
            request.Validated<string>("title")!,
            request.Validated<string>("source_branch")!,
            request.Validated<string?>("target_branch"),
            request.Validated<string?>("description") ?? "",
            request.Validated<bool?>("draft") ?? true);

        return created.Value is { } content
            ? Response.Json(await pullRequests.ContentPayload(workspace, content), StatusCode.Created)
            : Refused(created.Refusal!);
    }

    [Endpoint("Mark pull request ready", Description = "Takes a draft pull request of a repository of the Bitbucket workspace out of draft, so that its reviewers are asked. Needs the `write:pullrequest` scope, like createPullRequest. Answers it as searchRepositoryPullRequests lists it. `repository` is its slug, without the workspace (`api` for `team/api`)", OperationId = "markPullRequestReady")]
    [RawResponse(Json = "{" + Summary + """, "comment_count": 0, "reviewers": []}""", Description = "The pull request out of draft")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "No Bitbucket integration, or no such pull request the account can read")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "Your credentials lack one or more required privilege scopes."}""", Description = "Bitbucket refused it, for example a token without the write scope or a closed pull request")]
    [McpTool("mark_pull_request_ready", write: true)]
    public async Task<Response> MarkReady(Request request, string repository, long number)
    {
        var workspace = await CurrentWorkspaceId();
        var marked = await pullRequests.MarkReady(workspace, CurrentUserId(authentication), repository, number.ToString());

        return marked.Value is { } ready
            ? Response.Json((await pullRequests.SearchPayload(workspace, [ready]))[0])
            : Refused(marked.Refusal!);
    }

    [Endpoint("Comment pull request", Description = "Posts a comment in Markdown on a pull request of a repository of the Bitbucket workspace, with the Bitbucket account of the integration (its token needs the `write:pullrequest` scope). Answer a comment with `parent`, its id from readRepositoryPullRequest: the reply joins its thread, at its file and line. Otherwise give `path` for a comment on a file, and `line` for one of its lines in the new version, or neither for a general comment. `repository` is its slug, without the workspace (`api` for `team/api`)", OperationId = "commentPullRequest")]
    [RawResponse(Status = StatusCode.Created, Json = Comment, Description = "The posted comment")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "No Bitbucket integration, or no such pull request or parent comment the account can read")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "Your credentials lack one or more required privilege scopes."}""", Description = "Bitbucket refused the comment, for example a token without the write scope or a line out of the diff")]
    [McpTool("comment_pull_request", write: true)]
    public async Task<Response> CommentPullRequest(CommentPullRequestRequest request, string repository, long number)
    {
        var posted = await pullRequests.Comment(
            await CurrentWorkspaceId(),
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

    [Endpoint("Resolve pull request thread", Description = "Resolves a thread of comments of a pull request of a repository of the Bitbucket workspace, or reopens it with `resolved` false. `comment` is the id of the first comment of the thread, the one whose `parent` is null in readRepositoryPullRequest. Needs the `write:pullrequest` scope, like commentPullRequest", OperationId = "resolvePullRequestThread")]
    [RawResponse(Json = """{"comment": "301", "resolved": true}""", Description = "The thread in its new state")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Pull request not found"}""", Description = "No Bitbucket integration, or no such pull request or comment the account can read")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "Comment is already resolved."}""", Description = "Bitbucket refused, for example a thread already in that state or a reply instead of the first comment")]
    [McpTool("resolve_pull_request_thread", write: true)]
    public async Task<Response> ResolveThread(ResolvePullRequestThreadRequest request, string repository, long number, long comment)
    {
        var resolved = request.Validated<bool>("resolved");
        var refusal = await pullRequests.ResolveThread(await CurrentWorkspaceId(), repository, number.ToString(), comment.ToString(), resolved);

        return refusal is null
            ? Response.Json(new { comment = comment.ToString(), resolved })
            : Refused(refusal);
    }

    static Response Refused(PullRequestRefusal refusal) =>
        Response.Json(new { error = refusal.Message }, refusal.NotFound ? StatusCode.NotFound : StatusCode.UnprocessableContent);

    static Response PullRequestNotFound() => Response.Json(new { error = "Pull request not found" }, StatusCode.NotFound);
}
