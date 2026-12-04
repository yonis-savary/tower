using App.Requests.Rules;
using Cube.Routines;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public class ScheduledEventRequest : Request
{
    public override Rule GetRules() => Rules();

    protected static ObjectParam Rules() => Param.Object(new()
    {
        ["name"] = Param.String().WithValueCondition(
            name => ((string)name!).Length is > 0 and <= 100,
            "{key} must contain between 1 and 100 characters"),
        ["cron"] = Param.String(nullable: true).WithValueCondition(
            cron => ((string)cron!).Length <= 100 && IsCronExpression((string)cron),
            "{key} must be a cron expression of five fields, got {value}").Optional(),
        ["run_at"] = Param.Datetime(nullable: true).WithValueCondition(
            runAt => Instant.ToMinute(Instant.ToUniversalTime((string)runAt!)) > Instant.ToMinute(DateTime.UtcNow),
            "{key} must be a minute to come, got {value}").Optional(),
    }).With(TriggerEventRequest.EventRules()).WithCondition(
        values => values is IReadOnlyDictionary<string, object?> timing && (timing.GetValueOrDefault("cron") is null) != (timing.GetValueOrDefault("run_at") is null),
        "{key} must give either cron, for a recurring schedule, or run_at, for a one-time one");

    // In UTC, null for a recurring schedule
    public DateTime? RunAt() => Validated<string>("run_at") is { } runAt ? Instant.ToUniversalTime(runAt) : null;

    static bool IsCronExpression(string cron)
    {
        try
        {
            _ = new CronExpression(cron);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
