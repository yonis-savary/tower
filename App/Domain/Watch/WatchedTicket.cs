using App.Models;

namespace App.Domain.Watch;

public sealed record WatchedPullRequest(PullRequest PullRequest, int Approvals);

public sealed record WatchedTicket(TaskModel Task, IReadOnlyList<WatchedPullRequest> PullRequests);
