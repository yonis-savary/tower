using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Notifications;

// The text of the test notification, in the language of the browser that asks for it
public sealed class PushTestRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["title"] = Param.String()
                    .WithValueCondition(
                        title => ((string)title!).Length is > 0 and <= 100,
                        "{key} must contain between 1 and 100 characters"),
                ["body"] = Param.String()
                    .WithValueCondition(
                        body => ((string)body!).Length <= 300,
                        "{key} must contain 300 characters at most"),
            });
}
