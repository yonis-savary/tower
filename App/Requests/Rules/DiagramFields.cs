using System.Text;
using App.Domain.Diagrams;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static class DiagramFields
{
    public static Param Title() =>
        Param.String()
            .WithValueCondition(
                title => ((string)title!).Length is > 0 and <= DiagramService.MaxTitleLength,
                $"{{key}} must contain between 1 and {DiagramService.MaxTitleLength} characters");


    // Kept as text, like a flow graph: decoding it would turn an empty object into an empty list
    public static Param Content() =>
        Param.String(trim: false)
            .WithValueCondition(
                content => Encoding.UTF8.GetByteCount((string)content!) <= DiagramService.MaxContentBytes,
                $"{{key}} must not exceed {DiagramService.MaxContentBytes} bytes");
}
