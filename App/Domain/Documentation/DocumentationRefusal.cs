using Cube.Web.Http;

namespace App.Domain.Documentation;

public sealed record DocumentationRefusal(int Status, string Message)
{
    public static DocumentationRefusal InvalidParent(long parent) =>
        new(
            StatusCode.UnprocessableContent,
            $"Page {parent} cannot be the parent : it is unknown in this workspace, or it is the page itself or one of its sub-pages");


    public static DocumentationRefusal Conflict(long expected, long current) =>
        new(
            StatusCode.Conflict,
            $"The page changed since version {expected} : it is at version {current}, read it again before changing it");


    public static DocumentationRefusal EditNotFound(int index, int matches) =>
        new(
            StatusCode.UnprocessableContent,
            $"edits.{index}.old_text must appear exactly once in the content, found {matches} times");


    public static DocumentationRefusal ContentTooLong(int bytes) =>
        new(
            StatusCode.UnprocessableContent,
            $"The content would weigh {bytes} bytes, {DocumentationService.MaxContentBytes} at most");


    public static DocumentationRefusal CannotDelete(long page) =>
        new(
            StatusCode.Forbidden,
            $"Only the member who created page {page}, or the author of the workspace, can delete it");


    public static DocumentationRefusal CannotDeleteSubPages(long page, IEnumerable<long> subPages) =>
        new(
            StatusCode.Forbidden,
            $"Page {page} holds pages created by other members, which only they or the author of the workspace can delete : {string.Join(", ", subPages)}");


    public static DocumentationRefusal NotAnImage() =>
        new(StatusCode.UnprocessableContent, "The image must be a PNG, JPEG, GIF or WebP image, encoded in base64");


    public static DocumentationRefusal ImageTooLarge(long bytes) =>
        new(StatusCode.ContentTooLarge, $"The image weighs {bytes} bytes, {DocumentationImages.MaxSize} at most");
}

public sealed record DocumentationOutcome<T>(T? Value, DocumentationRefusal? Refusal) where T : class
{
    public static implicit operator DocumentationOutcome<T>(T value) => new(value, null);


    public static implicit operator DocumentationOutcome<T>(DocumentationRefusal refusal) => new(null, refusal);
}
