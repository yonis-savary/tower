<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import Message from 'primevue/message'
import PageMenu from '../components/PageMenu.vue'
import PageTitle from '../components/PageTitle.vue'
import TaskBacklog from '../components/TaskBacklog.vue'
import TaskBoard from '../components/TaskBoard.vue'
import TaskDialog from '../components/TaskDialog.vue'
import TaskNotesDialog from '../components/TaskNotesDialog.vue'
import TaskTimeline from '../components/TaskTimeline.vue'
import { useJiraStore } from '../stores/jira'
import { useTasksStore, type Task } from '../stores/tasks'
import { useWorkspaceStore } from '../stores/workspace'
import { NOTES_QUERY } from '../utils/globalShortcuts'

const { t } = useI18n()
const workspace = useWorkspaceStore()
const store = useTasksStore()
const jira = useJiraStore()
const route = useRoute()
const router = useRouter()

const tab = ref<'board' | 'backlog' | 'timeline'>('board')
const menu = computed(() => [
  { value: 'board' as const, icon: 'pi pi-th-large', label: t('tasks.board') },
  { value: 'backlog' as const, icon: 'pi pi-inbox', label: t('tasks.backlog') },
  { value: 'timeline' as const, icon: 'pi pi-chart-line', label: t('tasks.timeline.tab') },
])
const entry = computed(() => menu.value.find(({ value }) => value === tab.value))
const dialogVisible = ref(false)
const dialogTask = ref<Task | null>(null)
const dialogSprint = ref<number | null>(null)
const notesVisible = ref(false)
const notesSprint = ref<number | null>(null)

watch(() => workspace.current?.id, (id) => { if (id) void Promise.all([store.load(), jira.load()]) }, { immediate: true })

function openTask(task: Task) {
  dialogTask.value = task
  dialogVisible.value = true
}

// Opened from another screen through ?task=<id>, once the tasks are loaded
watch(
  () => [route.query.task, store.tasks] as const,
  ([id, tasks]) => {
    const task = id ? tasks.find((candidate) => candidate.id === Number(id)) : undefined
    if (!task) return

    openTask(task)
    void router.replace({ query: {} })
  },
  { immediate: true },
)

// Opened by the keyboard shortcut, once the sprints are known : on the most recent active sprint
watch(
  () => [route.query[NOTES_QUERY], store.loaded] as const,
  ([notes, loaded]) => {
    if (!notes || !loaded) return

    const latest = store.activeSprints.reduce<number | null>((found, { id }) => Math.max(found ?? id, id), null)
    takeNotes(latest)
    void router.replace({ query: {} })
  },
  { immediate: true },
)

function createTask(sprint: number | null) {
  dialogTask.value = null
  dialogSprint.value = sprint
  dialogVisible.value = true
}

function takeNotes(sprint: number | null) {
  notesSprint.value = sprint
  notesVisible.value = true
}
</script>

<template>
  <PageTitle :icon="entry?.icon" :label="entry?.label ?? t('nav.tasks')" />
  <Message v-if="store.failed" class="load-error" severity="error" :closable="false">{{ t('tasks.loadError') }}</Message>

  <PageMenu v-model="tab" :items="menu" :label="t('nav.tasks')" />
  <div v-show="tab === 'board'" class="page-section">
    <TaskBoard @open="openTask" @create="createTask" @notes="takeNotes" @backlog="tab = 'backlog'" />
  </div>
  <div v-show="tab === 'backlog'" class="page-section">
    <TaskBacklog @open="openTask" @create="createTask" @notes="takeNotes" />
  </div>
  <div v-if="tab === 'timeline'" class="page-section">
    <TaskTimeline @open="openTask" />
  </div>

  <TaskDialog v-model:visible="dialogVisible" :task="dialogTask" :sprint="dialogSprint" />
  <TaskNotesDialog v-model:visible="notesVisible" :sprint="notesSprint" />
</template>

<style scoped>
.load-error {
  margin-bottom: 1rem;
}
</style>
