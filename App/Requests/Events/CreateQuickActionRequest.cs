using System.Text;
using App.Domain.Events;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Events;

public sealed class CreateQuickActionRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= 100,
                        "{key} must contain between 1 and 100 characters"),
                ["description"] = Param.String(nullable: true)
                    .WithValueCondition(
                        description => ((string)description!).Length <= 255,
                        "{key} must contain at most 255 characters")
                    .Optional(),
                ["type"] = TriggerEventRequest.TypeRule(),
                // Kept as text: its parameters may stand where only a JSON value can
                ["payload"] = Param.String()
                    .WithValueCondition(
                        payload => Encoding.UTF8.GetByteCount((string)payload!) <= TriggerEventRequest.MaxPayloadBytes
                                   && PayloadTemplate.IsObjectTemplate((string)payload!),
                        "{key} must be a JSON object of 16 KiB at most, once each parameter is replaced by a value")
                    .WithValueCondition(
                        payload => PayloadTemplate.ConflictingDefaults((string)payload!).Count == 0,
                        "{key} gives two different defaults to one parameter"),
            });
}
