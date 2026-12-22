using System.Text;
using App.Domain.Documentation;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static class DocPageFields
{
    public static Param Title() =>
        Param.String()
            .WithValueCondition(
                title => ((string)title!).Length is > 0 and <= 255,
                "{key} must contain between 1 and 255 characters");


    public static Param Content() =>
        Param.String(trim: false)
            .WithValueCondition(
                content => Encoding.UTF8.GetByteCount((string)content!) <= DocumentationService.MaxContentBytes,
                $"{{key}} must not exceed {DocumentationService.MaxContentBytes} bytes");


    public static ArrayParam Tags() =>
        Param.Array(
                Param.String()
                    .WithValueCondition(
                        tag => ((string)tag!).Length is > 0 and <= DocumentationService.MaxTagLength,
                        $"{{key}} must contain between 1 and {DocumentationService.MaxTagLength} characters"))
            .MaxSize(DocumentationService.MaxTags);


    public static IReadOnlyList<string>? Strings(object? values) =>
        (values as IEnumerable<object?>)?.OfType<string>().ToList();
}
