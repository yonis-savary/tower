<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Tag from 'primevue/tag'
import Tooltip from 'primevue/tooltip'
import { useToast } from 'primevue/usetoast'
import PullRequestButton from './PullRequestButton.vue'
import IssueKeyDot from './IssueKeyDot.vue'
import { useJiraStore } from '../stores/jira'
import type { Task } from '../stores/tasks'

const props = defineProps<{ task: Task; showStatus?: boolean; sprintName?: string }>()
defineEmits<{ open: [] }>()

const { t } = useI18n()
const toast = useToast()
const jira = useJiraStore()

const vTooltip = Tooltip

const discussing = ref(false)

const issue = computed(() => (props.task.jira_issue === null ? undefined : jira.byId.get(props.task.jira_issue)))

async function discuss() {
  if (!issue.value) return

  discussing.value = true
  const sent = await jira.discuss(issue.value.id)
  discussing.value = false

  toast.add(sent
    ? { severity: 'success', summary: t('jira.discussSent', { key: issue.value.key }), life: 4000 }
    : { severity: 'error', summary: t('jira.discussError'), life: 5000 })
}
</script>

<template>
  <div class="task-card" role="button" tabindex="0" @click="$emit('open')" @keydown.enter="$emit('open')">
    <div class="task-card-main">
      <span class="task-card-title">{{ task.title }}</span>
      <i
        v-if="task.description.trim()"
        v-tooltip.top="{ value: task.description, class: 'task-description-tooltip' }"
        class="pi pi-info-circle task-card-description"
        tabindex="0"
        :aria-label="t('tasks.descriptionLabel')"
        @keydown.enter.stop
      />
      <Tag v-if="showStatus" :value="t(`tasks.status.${task.status}`)" severity="secondary" />
    </div>
    <small v-if="sprintName" class="task-card-sprint">{{ sprintName }}</small>

    <footer v-if="issue || task.link" class="task-card-footer">
      <span v-if="issue" class="task-card-issue">
        <a :href="issue.url" target="_blank" rel="noopener noreferrer" :title="t('jira.openInJira')" @click.stop @keydown.enter.stop><IssueKeyDot :issue-key="issue.key" />{{ issue.key }}</a>
        <small :title="t('tasks.issueStatus', { key: issue.key })">({{ issue.status }})</small>
      </span>
      <span class="task-card-actions">
        <a
          v-if="task.link"
          :href="task.link"
          target="_blank"
          rel="noopener noreferrer"
          class="card-action"
          :aria-label="t('tasks.openLink')"
          :title="task.link"
          @click.stop
          @keydown.enter.stop
        >
          <i class="pi pi-external-link" aria-hidden="true" />
        </a>
        <template v-if="issue">
          <PullRequestButton :issue-key="issue.key" />
          <button
            type="button"
            class="card-action"
            :aria-label="t('jira.discuss')"
            :title="t('jira.discuss')"
            :disabled="discussing"
            @click.stop="discuss"
            @keydown.enter.stop
          >
            <i :class="['pi', discussing ? 'pi-spin pi-spinner' : 'pi-comments']" aria-hidden="true" />
          </button>
        </template>
      </span>
    </footer>
  </div>
</template>

<style scoped>
.task-card-sprint {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

.task-card {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  padding: 0.625rem 0.75rem;
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  cursor: grab;
  user-select: none;
}

.task-card:hover {
  background: var(--p-content-hover-background);
}

.task-card:focus-visible {
  outline: 2px solid var(--p-primary-color);
  outline-offset: -2px;
}

.task-card-main,
.task-card-footer {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 0.5rem;
}

.task-card-footer {
  align-items: center;
}

.task-card-footer:not(:empty) {
  margin-top: .5em;
}

.task-card-issue {
  display: flex;
  align-items: baseline;
  gap: 0.375rem;
  min-width: 0;
  font-size: 0.875rem;
}

.task-card-issue small {
  min-width: 0;
  overflow: hidden;
  color: var(--p-text-muted-color);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.task-card-actions {
  display: flex;
  gap: 0.375rem;
  margin-left: auto;
}

.task-card-title {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
}

.task-card-description {
  margin-top: 0.2rem;
  color: var(--p-text-muted-color);
  cursor: help;
}


/* A long press moves the card (see utils/touchDrag) : it must not select its text or open the menu of the browser */
@media (hover: none) {
  .task-card {
    user-select: none;
    -webkit-touch-callout: none;
  }
}
</style>

<style>
/* The tooltip is appended to the body, out of reach of the scoped styles */
.p-tooltip.task-description-tooltip {
  width: max-content;
  max-width: min(48rem, calc(100vw - 2rem));
}

.task-description-tooltip .p-tooltip-text {
  max-height: 50vh;
  overflow: hidden;
  white-space: pre-line;
  overflow-wrap: anywhere;
}
</style>
