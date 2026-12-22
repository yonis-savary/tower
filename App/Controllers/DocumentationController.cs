using App.Domain.Documentation;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Documentation;
using App.Requests.Rules;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class DocumentationController(
    Authentication authentication,
    DocumentationService documentation,
    DocumentationImages images,
    DocPageResource pageResource,
    DocPageSummaryResource summaryResource,
    DocPageVersionResource versionResource,
    DocPageVersionSummaryResource versionSummaryResource,
    DocImageResource imageResource) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api/docs",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/pages", List),
                Route.Post("/pages", Create),
                Route.Get("/pages/{int:page}", Read),
                Route.Put("/pages/{int:page}", Update),
                Route.Delete("/pages/{int:page}", Delete),
                Route.Post("/pages/{int:page}/edits", Edit),
                Route.Get("/pages/{int:page}/versions", Versions),
                Route.Get("/versions/{int:version}", ReadVersion),
                Route.Post("/images", UploadImage),
                Route.Get("/images/{int:image}", Image),
            ]);


    [Endpoint(
        "List documentation pages",
        Description = "The pages of the documentation of the current workspace, sorted by title, without their content : read one with readDocPage. A page with a parent is a sub-page of it. Narrow the list with search (in the title and the content), tag, and include_archived to see archived pages too",
        OperationId = "listDocPages")]
    [ResourceResponse(
        typeof(DocPageSummaryResource),
        With = ["_updated_by"],
        IsArray = true,
        Description = "The pages")]
    [McpTool("list_doc_pages")]
    public async Task<object> List(ListDocPagesRequest request) =>
        summaryResource.Of(
            await documentation.ListPages(
                await CurrentWorkspaceId(),
                request.Validated<string>("search"),
                request.Validated<string>("tag"),
                request.Validated<bool?>("include_archived") ?? false));


    [Endpoint(
        "Create documentation page",
        Description = "Adds a page to the documentation of the current workspace. The content is Markdown : fenced code blocks are highlighted, ```mermaid blocks are drawn as diagrams, and images uploaded with uploadDocImage are shown with their markdown snippet. Give a parent to make it a sub-page",
        OperationId = "createDocPage")]
    [ResourceResponse(
        typeof(DocPageResource),
        With = ["_updated_by"],
        Status = StatusCode.Created,
        Description = "The page, at version 1")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Page 12 cannot be the parent"}""",
        Description = "Unknown parent, or an invalid field")]
    [McpTool("create_doc_page", write: true)]
    public async Task<Response> Create(CreateDocPageRequest request)
    {
        var created = await documentation.CreatePage(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("title")!,
            request.Validated<string>("content") ?? "",
            request.Validated<long?>("parent"),
            DocPageFields.Strings(request.Validated("tags")) ?? []);

        return created.Refusal is { } refusal
            ? Refused(refusal)
            : Response.Json(pageResource.Of(created.Value!), StatusCode.Created);
    }


    [Endpoint(
        "Read documentation page",
        Description = "A page of the documentation with its Markdown content and its version : give that version back when changing the page, so that a change made in the meantime is not overwritten",
        OperationId = "readDocPage")]
    [ResourceResponse(
        typeof(DocPageResource),
        With = ["_updated_by"],
        Description = "The page")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the current workspace")]
    [McpTool("get_doc_page")]
    public async Task<object> Read(Request request, long page) =>
        await documentation.FindPage(await CurrentWorkspaceId(), page) is { } found
            ? pageResource.Of(found)
            : PageNotFound();


    [Endpoint(
        "Update documentation page",
        Description = "Changes the title, the whole content, the tags, the parent (null for a top-level page) or the archived state of a page : archiving or restoring a page does the same to all its sub-pages. A left out field is kept. Give the version read with readDocPage : the change is refused with a 409 if the page changed since. To change a few passages of a long page, prefer editDocPage",
        OperationId = "updateDocPage")]
    [ResourceResponse(
        typeof(DocPageResource),
        With = ["_updated_by"],
        Description = "The page")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "The page changed since version 3"}""",
        Description = "The page is no longer at the given version")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Page 12 cannot be the parent"}""",
        Description = "Unknown parent, the page itself or one of its sub-pages, or an invalid field")]
    [McpTool("update_doc_page", write: true)]
    public async Task<object> Update(UpdateDocPageRequest request, long page)
    {
        if (await documentation.FindPage(await CurrentWorkspaceId(), page) is not { } found)
            return PageNotFound();

        return Answer(
            await documentation.UpdatePage(
                found,
                CurrentUserId(authentication),
                request.Validated<long?>("version"),
                request.Validated<string>("title") ?? found.Title,
                request.Validated<string>("content") ?? found.Content,
                DocPageFields.Strings(request.Validated("tags")) ?? found.TagList,
                request.Gives("parent") ? request.Validated<long?>("parent") : found.Parent,
                request.Validated<bool?>("archived") ?? found.IsArchived));
    }


    [Endpoint(
        "Delete documentation page",
        Description = "Deletes a page with all its sub-pages and their versions. Only the member who created the page, or the author of the workspace, can delete it",
        OperationId = "deleteDocPage")]
    [NoContentResponse("The page and its sub-pages are deleted")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the member who created page 12, or the author of the workspace, can delete it"}""",
        Description = "The current user neither created the page nor the workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the current workspace")]
    public async Task<Response> Delete(Request request, long page)
    {
        if (await documentation.FindPage(await CurrentWorkspaceId(), page) is not { } found)
            return PageNotFound();

        return await documentation.DeletePage(found, CurrentUserId(authentication)) is { } refusal
            ? Refused(refusal)
            : Response.NoContent();
    }


    [Endpoint(
        "Edit documentation page",
        Description = "Replaces passages of the content of a page : each old_text must appear exactly once in the content, and is replaced by its new_text. The edits apply in order, all or none. Give the version read with readDocPage to be refused with a 409 if the page changed since",
        OperationId = "editDocPage")]
    [ResourceResponse(
        typeof(DocPageResource),
        With = ["_updated_by"],
        Description = "The page")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "The page changed since version 3"}""",
        Description = "The page is no longer at the given version")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "edits.0.old_text must appear exactly once in the content, found 0 times"}""",
        Description = "A passage is missing or ambiguous, or the content would be too long")]
    [McpTool("edit_doc_page", write: true)]
    public async Task<object> Edit(EditDocPageRequest request, long page)
    {
        if (await documentation.FindPage(await CurrentWorkspaceId(), page) is not { } found)
            return PageNotFound();

        return Answer(
            await documentation.EditPage(
                found,
                CurrentUserId(authentication),
                request.Validated<long?>("version"),
                request.Edits()));
    }


    [Endpoint(
        "List documentation page versions",
        Description = "The versions of a page kept for 31 days, newest first, without their content : who wrote each one, and through which agent token. Read one with readDocPageVersion",
        OperationId = "listDocPageVersions")]
    [ResourceResponse(
        typeof(DocPageVersionSummaryResource),
        With = ["_user"],
        IsArray = true,
        Description = "The versions")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the current workspace")]
    [McpTool("list_doc_page_versions")]
    public async Task<object> Versions(Request request, long page) =>
        await documentation.FindPage(await CurrentWorkspaceId(), page) is { } found
            ? versionSummaryResource.Of(await documentation.VersionsOf(found))
            : PageNotFound();


    [Endpoint(
        "Read documentation page version",
        Description = "A past version of a page, with its whole Markdown content",
        OperationId = "readDocPageVersion")]
    [ResourceResponse(
        typeof(DocPageVersionResource),
        With = ["_user"],
        Description = "The version")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Version not found"}""",
        Description = "No such version in the current workspace")]
    [McpTool("get_doc_page_version")]
    public async Task<object> ReadVersion(Request request, long version) =>
        await documentation.FindVersion(await CurrentWorkspaceId(), version) is { } found
            ? versionResource.Of(found)
            : Response.Json(new { error = "Version not found" }, StatusCode.NotFound);


    [Endpoint(
        "Upload documentation image",
        Description = "Stores an image for the documentation of the current workspace : PNG, JPEG, GIF or WebP, 5 MiB at most, its bytes encoded in base64. Put the markdown snippet of the answer in a page to show it",
        OperationId = "uploadDocImage")]
    [ResourceResponse(
        typeof(DocImageResource),
        Status = StatusCode.Created,
        Description = "The image")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "The image must be a PNG, JPEG, GIF or WebP image"}""",
        Description = "Not base64, or not an accepted image")]
    [RawResponse(
        Status = StatusCode.ContentTooLarge,
        Json = """{"error": "The image weighs 6000000 bytes"}""",
        Description = "Over 5 MiB")]
    [McpTool("upload_doc_image", write: true)]
    public async Task<Response> UploadImage(UploadDocImageRequest request)
    {
        var stored = await images.Store(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("name")!,
            request.Validated<Upload>("content")!);

        return stored.Refusal is { } refusal
            ? Refused(refusal)
            : Response.Json(imageResource.Of(stored.Value!), StatusCode.Created);
    }


    [Endpoint(
        "Get documentation image",
        Description = "An image of the documentation, as referenced by the pages (/api/docs/images/{image})",
        OperationId = "getDocImage")]
    [RawResponse(
        MimeType = "image/png",
        Description = "The image, with its own type")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Image not found"}""",
        Description = "No such image in the current workspace")]
    [McpTool("get_doc_image")]
    public async Task<Response> Image(Request request, long image)
    {
        if (await images.Find(await CurrentWorkspaceId(), image) is not { } found)
            return Response.Json(new { error = "Image not found" }, StatusCode.NotFound);

        return Response.Bytes(images.ContentOf(found), found.Type)
            .WithHeaders(
                new Dictionary<string, string>
                {
                    // An image never changes: a new upload gets a new address
                    ["Cache-Control"] = "private, max-age=31536000, immutable",
                    ["X-Content-Type-Options"] = "nosniff",
                    ["Content-Security-Policy"] = "default-src 'none'; sandbox",
                });
    }


    object Answer(DocumentationOutcome<DocPage> outcome) =>
        outcome.Refusal is { } refusal ? Refused(refusal) : pageResource.Of(outcome.Value!);


    static Response Refused(DocumentationRefusal refusal) =>
        Response.Json(new { error = refusal.Message }, refusal.Status);


    static Response PageNotFound() => Response.Json(new { error = "Page not found" }, StatusCode.NotFound);
}
