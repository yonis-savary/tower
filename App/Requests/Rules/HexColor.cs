using System.Text.RegularExpressions;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static partial class HexColor
{
    public static Param Param() =>
        Cube.Web.Http.Rules.Param.String(nullable: true)
            .WithValueCondition(
                color => Color().IsMatch((string)color!),
                "{key} must be a color like #3b82f6, or null");


    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Color();
}
