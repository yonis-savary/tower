<script setup lang="ts">
import { onBeforeUnmount } from 'vue'
import { useI18n } from 'vue-i18n'
import { useWatchStore } from '../stores/watch'
import { pipelineDisplay } from '../utils/pipelines'

const { t, locale } = useI18n()
const watch = useWatchStore()

const MINUTE = 60_000
const HOUR = 60 * MINUTE
const DAY = 24 * HOUR

function age(at: string): string {
  const elapsed = Math.max(0, watch.refreshedAt - Date.parse(at))
  const [unit, length] = elapsed >= DAY ? (['day', DAY] as const) : elapsed >= HOUR ? (['hour', HOUR] as const) : (['minute', MINUTE] as const)
  return new Intl.NumberFormat(locale.value, { style: 'unit', unit, unitDisplay: 'narrow' }).format(Math.floor(elapsed / length))
}

onBeforeUnmount(watch.close)
</script>

<template>
  <Teleport v-if="watch.container" :to="watch.container">
    <main class="watch">
      <p v-if="watch.failed" class="notice failed" role="status">{{ t('watch.failed') }}</p>
      <p v-else-if="watch.tickets?.length === 0" class="notice">{{ t('watch.empty') }}</p>

      <ul class="tickets">
        <li v-for="ticket in watch.tickets" :key="ticket.task" :class="['ticket', ticket.agent_state]">
          <div class="line">
            <span v-if="ticket.key && ticket.url" class="issue">
              <a class="key" :href="ticket.url" target="_blank" rel="noopener noreferrer" :title="ticket.title">{{ ticket.key }}</a>
              <span class="jira-status" :title="t('tasks.issueStatus', { key: ticket.key })">({{ ticket.jira_status }})</span>
            </span>
            <span v-else class="title" :title="ticket.title">{{ ticket.title }}</span>

            <a
              v-for="pullRequest in ticket.pull_requests"
              :key="pullRequest.id"
              :class="['pull-request', pipelineDisplay(pullRequest.pipeline_status).tone]"
              :href="pullRequest.url"
              target="_blank"
              rel="noopener noreferrer"
              :title="`${pullRequest.repository} #${pullRequest.number} · ${t(`mergeRequests.pipeline.${pullRequest.pipeline_status}`)} · ${t('jira.approvals', { count: pullRequest.approvals }, pullRequest.approvals)}`"
              :aria-label="`${pullRequest.repository} #${pullRequest.number} · ${t(`mergeRequests.pipeline.${pullRequest.pipeline_status}`)} · ${t('jira.approvals', { count: pullRequest.approvals }, pullRequest.approvals)}`"
            >
              <i :class="pipelineDisplay(pullRequest.pipeline_status).icon ?? 'pi pi-minus'" aria-hidden="true" />
              <i v-for="index in pullRequest.approvals" :key="index" class="pi pi-thumbs-up-fill approval" aria-hidden="true" />
            </a>
          </div>

          <div v-if="ticket.agent_status" class="line status">
            <span class="text" :title="ticket.agent_status">
              <span v-if="ticket.agent_state" class="state">{{ t(`watch.state.${ticket.agent_state}`) }} · </span>{{ ticket.agent_status }}
            </span>
            <time v-if="ticket.agent_status_at" :datetime="ticket.agent_status_at">{{ age(ticket.agent_status_at) }}</time>
          </div>
        </li>
      </ul>
    </main>
  </Teleport>
</template>

<style scoped>
.watch {
  font-size: 0.8125rem;
  line-height: 1.35;
}

.notice {
  margin: 0;
  padding: 0.5rem 0.625rem;
  color: var(--p-text-muted-color);
}

.notice.failed {
  color: light-dark(var(--p-red-600), var(--p-red-400));
}

.tickets {
  margin: 0;
  padding: 0;
  list-style: none;
}

.ticket {
  --state: transparent;
  padding: 0.375rem 0.625rem 0.375rem 0.4375rem;
  border-left: 3px solid var(--state);
  border-bottom: 1px solid var(--p-content-border-color);
  background: var(--p-content-background);
}

.working {
  --state: light-dark(var(--p-blue-600), var(--p-blue-400));
}

.waiting {
  --state: light-dark(var(--p-orange-600), var(--p-orange-400));
}

.blocked {
  --state: light-dark(var(--p-red-600), var(--p-red-400));
}

.done {
  --state: light-dark(var(--p-green-600), var(--p-green-400));
}

.line {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}

.issue {
  flex: 1;
  display: flex;
  align-items: baseline;
  gap: 0.375rem;
  min-width: 0;
}

.title,
.text {
  flex: 1;
}

.title,
.text,
.jira-status {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.title {
  font-weight: 600;
}

.key {
  flex: none;
  color: var(--p-text-color);
  font-weight: 700;
  text-decoration: none;
}

.jira-status {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
  font-weight: 300;
}

.key:hover {
  text-decoration: underline;
}

.status {
  color: var(--p-text-muted-color);
}

.state {
  color: var(--state);
  font-weight: 600;
}

time {
  flex: none;
  font-size: 0.6875rem;
}

.pull-request {
  flex: none;
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  color: var(--tone);
  text-decoration: none;
}

.pull-request .pi {
  font-size: 0.75rem;
}

.approval {
  color: light-dark(var(--p-green-600), var(--p-green-400));
}

.success {
  --tone: light-dark(var(--p-green-600), var(--p-green-400));
}

.failed {
  --tone: light-dark(var(--p-red-600), var(--p-red-400));
}

.running {
  --tone: light-dark(var(--p-blue-600), var(--p-blue-400));
}
</style>
