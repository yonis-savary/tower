using App.Domain.Integrations;
using App.Domain.Integrations.Jira;
using Cube.Routines;

namespace App.Schedules;

public sealed class IntegrationSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler
            .Add("* * * * *", Inject<PullRequestSync>().SyncAll)
            .Add("* * * * *", Inject<JiraIssueSync>().SyncAll)
            .Add("0 0 * * *", Inject<IntegrationService>().PurgeClosedPullRequests);
}
