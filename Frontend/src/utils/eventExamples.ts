type Payload = Record<string, unknown>

const TASK: Payload = { task: 42, title: 'Prepare the demo', status: 'in_review', sprint: 7 }
const SPRINT: Payload = { sprint: 7, name: 'Sprint 12' }
const PULL_REQUEST: Payload = {
  source: 'bitbucket',
  id: 318,
  repository: 'team/api',
  title: 'Fix the login',
  url: 'https://bitbucket.org/team/api/pull-requests/318',
}
const ISSUE: Payload = { source: 'jira', key: 'PLAT-12', summary: 'Fix the login', url: 'https://team.atlassian.net/browse/PLAT-12' }
const AGENDA_ITEM: Payload = {
  item: 9,
  title: 'Weekly review',
  starts_at: '2026-12-08T14:00:00+01:00',
  ends_at: '2026-12-08T15:00:00+01:00',
  all_day: false,
  link: 'https://meet.example.com/weekly',
  color: '#3b82f6',
  recurrence: { frequency: 'weekly', interval: 1, weekdays: [2], until: null },
  participants: [{ id: 1, email: 'alice@example.com' }],
}
const USER: Payload = { user: 1, email: 'alice@example.com' }

/** The payload of each event Tower sends by itself, as a device or a flow receives it */
export const EVENT_EXAMPLES: Record<string, Payload> = {
  'task.created': TASK,
  'task.updated': { ...TASK, previous_title: 'Prepare demo' },
  'task.status_changed': { ...TASK, from: 'in_progress', to: 'in_review' },
  'task.sprint_changed': { ...TASK, from: null, to: 'Sprint 12' },

  'sprint.created': SPRINT,
  'sprint.opened': SPRINT,
  'sprint.closed': SPRINT,
  'sprint.link_added': { ...SPRINT, link: 'Release notes' },
  'sprint.link_updated': { ...SPRINT, link: 'Release notes' },
  'sprint.link_removed': { ...SPRINT, link: 'https://example.com/notes' },
  'sprint.doc_page_added': { ...SPRINT, page: 'Deployment checklist' },
  'sprint.doc_page_removed': { ...SPRINT, page: 'Deployment checklist' },
  'sprint.diagram_added': { ...SPRINT, diagram: 'Invoice sending' },
  'sprint.diagram_removed': { ...SPRINT, diagram: 'Invoice sending' },

  'pr.opened': PULL_REQUEST,
  'pr.merged': PULL_REQUEST,
  'pr.declined': { ...PULL_REQUEST, state: 'declined' },
  'pr.pipeline.failed': { ...PULL_REQUEST, from: 'running', to: 'failed' },
  'pr.pipeline.succeeded': { ...PULL_REQUEST, from: 'running', to: 'success' },
  'pr.review.approved': { ...PULL_REQUEST, reviewer: 'Bob' },
  'pr.review.changes_requested': { ...PULL_REQUEST, reviewer: 'Bob' },
  'pr.commented': { ...PULL_REQUEST, count: 2, from: 3, to: 5 },
  'pr.pushed': { ...PULL_REQUEST, branch: 'fix/login', from: '4f2a9c1e', to: 'b81d07aa' },
  'pr.ready': PULL_REQUEST,
  'pr.retargeted': { ...PULL_REQUEST, from: 'main', to: 'release/2.4' },

  'jira.issue.assigned': ISSUE,
  'jira.issue.done': { ...ISSUE, status: 'Done' },
  'jira.issue.unassigned': { ...ISSUE, status: 'In Progress', assignee: 'Bob' },
  'jira.issue.status_changed': { ...ISSUE, from: 'In Progress', to: 'In Review', from_category: 'in_progress', to_category: 'in_progress' },
  'jira.issue.sprint_changed': { ...ISSUE, from: 'Sprint 4', to: 'Sprint 5' },
  'jira.issue.priority_changed': { ...ISSUE, from: 'Medium', to: 'High' },
  'jira.issue.updated': { ...ISSUE, fields: ['summary'], previous_summary: 'Fix login' },

  'agenda.item.created': AGENDA_ITEM,
  'agenda.item.updated': { ...AGENDA_ITEM, item: 15, recurrence: null, series: 9, occurrence: '2026-12-08', scope: 'occurrence' },
  'agenda.item.deleted': { ...AGENDA_ITEM, occurrence: '2026-12-08', scope: 'occurrence' },
  'agenda.item.upcoming': { ...AGENDA_ITEM, minutes: 10, occurrence: '2026-12-08' },

  'user.logged_in': USER,
  'user.login_failed': USER,

  'ai.discuss': {
    ...ISSUE,
    project: 'Platform',
    issue_type: 'Bug',
    priority: 'High',
    status: 'In Progress',
    sprint: 'Sprint 4',
    assignee: 'Alice',
    reporter: 'Bob',
    labels: ['auth'],
    description: 'h2. Steps\n...',
    comments: [{ author: 'Bob', created: '2026-11-10T10:00:00.000+0100', body: 'Seen in production' }],
  },
}

export function exampleOf(type: string): string | null {
  const payload = EVENT_EXAMPLES[type]
  return payload ? JSON.stringify(payload, null, 2) : null
}
