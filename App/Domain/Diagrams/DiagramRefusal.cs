using Cube.Web.Http;

namespace App.Domain.Diagrams;

public sealed record DiagramRefusal(int Status, string Message)
{
    public static DiagramRefusal InvalidContent(string problem) => new(StatusCode.UnprocessableContent, problem);


    public static DiagramRefusal Conflict(long expected, long current) =>
        new(
            StatusCode.Conflict,
            $"The diagram changed since version {expected} : it is at version {current}, read it again before changing it");


    public static DiagramRefusal CannotDelete(long diagram) =>
        new(
            StatusCode.Forbidden,
            $"Only the member who created diagram {diagram}, or the author of the workspace, can delete it");
}

public sealed record DiagramOutcome<T>(T? Value, DiagramRefusal? Refusal) where T : class
{
    public static implicit operator DiagramOutcome<T>(T value) => new(value, null);


    public static implicit operator DiagramOutcome<T>(DiagramRefusal refusal) => new(null, refusal);
}
