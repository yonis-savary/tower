<script setup lang="ts">
import CodeBlock from '../../../components/CodeBlock.vue'
import EventPayloadExamples from '../../../components/EventPayloadExamples.vue'
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()

const quickActionExample = `
{
  "title": "Deploy {{env=prod}}",
  "ticket": {{ticket}},
  "env": "{{env}}"
}
`
</script>

<template>
  <h2>Events</h2>
  <p class="lead">What Tower sends to the connected devices, when, and with which data.</p>

  <h3>Receiving an event</h3>
  <p>
    A device receives the events its configuration <strong>listens</strong> to, and the connector runs the commands of its
    handlers for each of them, with the whole message as JSON on their standard input: <code>type</code>,
    <code>id</code> (history line), <code>delivery</code>, <code>workspace</code>, <code>event</code> and
    <code>payload</code>. Everything is detailed in
    <a href="#" @click.prevent="$emit('open', 'connector')">Connector</a>; this page describes the <code>payload</code> of
    each event.
  </p>

  <p>
    A flow receives the same <code>payload</code>, on the output of its <em>Event received</em> block. In the flow editor,
    the <em>Catalog</em> section shows the example of each event below.
  </p>

  <h3>Tasks</h3>
  <p>
    Always present: <code>task</code> (id), <code>title</code>, <code>status</code> and <code>sprint</code> (id,
    <code>null</code> in the backlog). The statuses are <code>todo</code>, <code>in_progress</code>, <code>in_review</code>,
    <code>finalizing</code>, <code>done</code> and <code>cancelled</code>.
  </p>
  <table>
    <thead><tr><th>Event</th><th>When</th><th>Extra fields</th></tr></thead>
    <tbody>
      <tr><td><code>task.created</code></td><td>a task is created</td><td></td></tr>
      <tr><td><code>task.updated</code></td><td>its title or description changes</td><td><code>previous_title</code></td></tr>
      <tr><td><code>task.status_changed</code></td><td>its status changes</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>task.sprint_changed</code></td><td>it moves to another sprint</td><td><code>from</code>, <code>to</code>: sprint names, <code>null</code> for the backlog</td></tr>
    </tbody>
  </table>
  <EventPayloadExamples :types="['task.created', 'task.updated', 'task.status_changed', 'task.sprint_changed']" />

  <h3>Sprints</h3>
  <p><code>sprint</code> (id) and <code>name</code>.</p>
  <table>
    <thead><tr><th>Event</th><th>When</th></tr></thead>
    <tbody>
      <tr><td><code>sprint.created</code></td><td>a sprint is planned</td></tr>
      <tr><td><code>sprint.opened</code></td><td>it becomes active, alongside the other active sprints</td></tr>
      <tr><td><code>sprint.closed</code></td><td>it is closed</td></tr>
      <tr><td><code>sprint.link_added</code>, <code>sprint.link_updated</code>, <code>sprint.link_removed</code></td><td>a link of the sprint is added, edited or removed; <code>link</code>: its label, or its address</td></tr>
      <tr><td><code>sprint.doc_page_added</code>, <code>sprint.doc_page_removed</code></td><td>a doc page is linked to the sprint or removed from it; <code>page</code>: its title</td></tr>
      <tr><td><code>sprint.diagram_added</code>, <code>sprint.diagram_removed</code></td><td>a diagram is linked to the sprint or removed from it; <code>diagram</code>: its title</td></tr>
    </tbody>
  </table>

<EventPayloadExamples :types="['sprint.created', 'sprint.opened', 'sprint.closed', 'sprint.link_added', 'sprint.link_updated', 'sprint.link_removed', 'sprint.doc_page_added', 'sprint.doc_page_removed', 'sprint.diagram_added', 'sprint.diagram_removed']" />

  <h3>Merge requests</h3>
  <p>
    Always present: <code>source</code> (<code>bitbucket</code> or <code>github</code>), <code>id</code>, <code>repository</code>,
    <code>title</code> and <code>url</code>. These events come from the synchronization, every 5 minutes.
  </p>
  <table>
    <thead><tr><th>Event</th><th>When</th><th>Extra fields</th></tr></thead>
    <tbody>
      <tr><td><code>pr.opened</code></td><td>a merge request opens</td><td></td></tr>
      <tr><td><code>pr.merged</code></td><td>it is merged</td><td></td></tr>
      <tr><td><code>pr.declined</code></td><td>it closes otherwise: declined, superseded, not found</td><td><code>state</code>, <code>null</code> when not found</td></tr>
      <tr><td><code>pr.pipeline.failed</code></td><td>its pipeline fails</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.pipeline.succeeded</code></td><td>its pipeline succeeds</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.review.approved</code></td><td>a reviewer approves</td><td><code>reviewer</code></td></tr>
      <tr><td><code>pr.review.changes_requested</code></td><td>a reviewer requests changes</td><td><code>reviewer</code></td></tr>
      <tr><td><code>pr.commented</code></td><td>new comments arrive</td><td><code>count</code> (the new ones), <code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.pushed</code></td><td>a new commit lands on the source branch</td><td><code>branch</code>, <code>from</code>, <code>to</code> (commits)</td></tr>
      <tr><td><code>pr.ready</code></td><td>it leaves the draft state</td><td></td></tr>
      <tr><td><code>pr.retargeted</code></td><td>its target branch changes</td><td><code>from</code>, <code>to</code></td></tr>
    </tbody>
  </table>

<EventPayloadExamples :types="['pr.opened', 'pr.merged', 'pr.declined', 'pr.pipeline.failed', 'pr.pipeline.succeeded', 'pr.review.approved', 'pr.review.changes_requested', 'pr.commented', 'pr.pushed', 'pr.ready', 'pr.retargeted']" />

  <h3>Jira issues</h3>
  <p>
    Always present: <code>source</code> (<code>jira</code>), <code>key</code>, <code>summary</code> and <code>url</code>.
    Only <strong>your</strong> issues, the ones assigned to the account of the token, send events: the other issues of the
    board are shown without sending anything. Synchronization every 5 minutes.
  </p>
  <table>
    <thead><tr><th>Event</th><th>When</th><th>Extra fields</th></tr></thead>
    <tbody>
      <tr><td><code>jira.issue.assigned</code></td><td>an issue of the board becomes yours</td><td></td></tr>
      <tr><td><code>jira.issue.done</code></td><td>one of yours is done: "done" category, or last column of the board</td><td><code>status</code></td></tr>
      <tr><td><code>jira.issue.unassigned</code></td><td>one of yours is not anymore: reassigned, out of the board, deleted</td><td><code>status</code>, <code>assignee</code></td></tr>
      <tr><td><code>jira.issue.status_changed</code></td><td>its status changes, in Jira or by a drag and drop in Tower</td><td><code>from</code>, <code>to</code>, <code>from_category</code>, <code>to_category</code></td></tr>
      <tr><td><code>jira.issue.sprint_changed</code></td><td>it moves to another sprint</td><td><code>from</code>, <code>to</code>: names, <code>null</code> without sprint</td></tr>
      <tr><td><code>jira.issue.priority_changed</code></td><td>its priority changes</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>jira.issue.updated</code></td><td>its summary or type changes</td><td><code>fields</code>, <code>previous_summary</code></td></tr>
    </tbody>
  </table>
  <p>The categories are <code>todo</code>, <code>in_progress</code> or <code>done</code>.</p>
  <EventPayloadExamples :types="['jira.issue.assigned', 'jira.issue.done', 'jira.issue.unassigned', 'jira.issue.status_changed', 'jira.issue.sprint_changed', 'jira.issue.priority_changed', 'jira.issue.updated']" />

  <h3>Agenda</h3>
  <p>
    The item: <code>item</code> (id), <code>title</code>, <code>starts_at</code>, <code>ends_at</code>,
    <code>all_day</code>, <code>link</code>, <code>color</code>, <code>recurrence</code> (<code>null</code> for a single
    item) and <code>participants</code> (<code>id</code>, <code>email</code>; empty when it concerns everyone).
  </p>
  <table>
    <thead><tr><th>Event</th><th>When</th><th>Extra fields</th></tr></thead>
    <tbody>
      <tr><td><code>agenda.item.created</code></td><td>an item is created</td><td></td></tr>
      <tr><td><code>agenda.item.updated</code></td><td>it is edited</td><td>for one occurrence or the following ones of a series: <code>series</code> (id of the series), <code>occurrence</code> (day), <code>scope</code></td></tr>
      <tr><td><code>agenda.item.deleted</code></td><td>it is deleted</td><td>for one occurrence or the following ones: <code>occurrence</code>, <code>scope</code></td></tr>
      <tr><td><code>agenda.item.upcoming</code></td><td>it starts soon, as set by the reminder of the workspace; never for an all-day item</td><td><code>minutes</code>, and <code>occurrence</code> for a recurring item</td></tr>
    </tbody>
  </table>
  <p>The scopes are <code>occurrence</code> and <code>following</code>.</p>
<EventPayloadExamples :types="['agenda.item.created', 'agenda.item.updated', 'agenda.item.deleted', 'agenda.item.upcoming']" />

  <h3>Sign-ins</h3>
  <p>
    <code>user</code> (id) and <code>email</code>, sent to every workspace of the account. <code>user.login_failed</code>
    is only sent when the address is the one of an account.
  </p>
  <table>
    <thead><tr><th>Event</th><th>When</th></tr></thead>
    <tbody>
      <tr><td><code>user.logged_in</code></td><td>someone signs in</td></tr>
      <tr><td><code>user.login_failed</code></td><td>a sign-in fails on an existing account</td></tr>
    </tbody>
  </table>
<EventPayloadExamples :types="['user.logged_in', 'user.login_failed']" />

  <h3>AI discussion</h3>
  <p>
    <code>ai.discuss</code> is sent when you click <em>Discuss</em>, on a Jira issue or on a task linked to an issue. The
    issue is read from Jira at that moment; the description and the last 20 comments are in Jira wiki text. A handler
    listening to it can, for instance, open a Claude Code session with this content.
  </p>
  <EventPayloadExamples :types="['ai.discuss']" />

  <h3>Events triggered by hand</h3>
  <p>
    From the Events screen, or through a quick action: the type and the payload are the ones you entered. In the History,
    they show as <em>Event launched</em>.
  </p>
  <p>
    The payload of a quick action can have parameters: <code v-pre>{{ticket}}</code>, or <code v-pre>{{env=prod}}</code>
    with a default value. Each launch asks for their values, the same value replaces every occurrence of a parameter,
    then Tower checks that the result is a JSON object. The replacement happens in the text: inside quotes, the value
    stays a string; outside quotes, it must be JSON, so <code>5</code> gives a number, <code>true</code> a boolean and
    <code>{"a": 1}</code> an object.
  </p>
  <CodeBlock :code="quickActionExample" language="json" filename="deploy.start" />

  <h3>What is not sent</h3>
  <p>
    Device connections and disconnections, and the creation or revocation of configurations, are only written in the
    History.
  </p>
</template>
