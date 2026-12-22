using App.Domain.AccessKeys;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.AccessKeys;

public sealed class ListenRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["listen"] = ListenRule() });


    public static ArrayParam ListenRule() =>
        Param.Array(Param.String())
            .WithValueCondition(
                listen => ((IReadOnlyList<object?>)listen!).Count <= AccessKeyService.MaxListenPatterns
                          && ((IReadOnlyList<object?>)listen!).All(pattern =>
                              pattern is string text && AccessKeyService.ListenPattern().IsMatch(text)),
                "{key} must list up to 20 event patterns, made of lowercase letters, digits, dots, dashes, underscores, * and ?");


    public static IReadOnlyList<string>? PatternsOf(object? validated) =>
        validated is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : null;


    public IReadOnlyList<string> Listen() => PatternsOf(Validated<object?>("listen"))!;
}
